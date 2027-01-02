# EncDotNet.S100.Datasets.Pipelines

This package turns a dataset file into a dataset processor (`IDatasetProcessor`)
that renders, picks, lists features and validates in the same way for every
product. It contains one processor per product, the `DatasetPipelineFactory`
that detects a file's product and creates its processor, the exchange-set
loader, the headless pick services, and the headless compositor that applies
the S-98 interoperability rules. SoundCharts, `s100` and the MCP server are
built on it.

Most applications should use the [`EncDotNet.S100`](../EncDotNet.S100/README.md)
package, which sets this package up with the bundled feature and portrayal
catalogues. Reference this package directly when you need control over the
catalogues, the CRS handling or the pipeline itself.

## Install

```bash
dotnet add package EncDotNet.S100.Datasets.Pipelines
```

## Create a processor and validate a dataset

The example uses `BundledDatasetProcessorFactory` from the `EncDotNet.S100`
package, which creates processors with the bundled catalogues:

```csharp
using EncDotNet.S100;
using EncDotNet.S100.Datasets.Pipelines;

using var factory = BundledDatasetProcessorFactory.Create();
IDatasetProcessor processor = factory.CreateProcessor("path/to/dataset.000");

Console.WriteLine($"{processor.Spec}, extent {processor.Metadata.Extent}");

var report = processor.Validate();
if (report is null)
    Console.WriteLine("No rule pack for this product.");
else
    foreach (var finding in report.Findings)
        Console.WriteLine($"{finding.RuleId} {finding.Severity}: {finding.Message}");

(processor as IDisposable)?.Dispose();
```

Keep the factory alive while you use its processors; it owns the catalogue
caches they share.

To choose the catalogues, Lua engine or CRS transforms yourself, construct a
`DatasetPipelineFactory`. It takes a `PortrayalCatalogueManager`, an
`ILuaEngine`, an `ICrsTransformFactory`, a `FeatureCatalogueManager` and an
`IDisplayPlaneAuthorityProvider`, plus an optional shared
`IPortrayalInstructionCache` and an optional `ProductRegistry`. A registry
with a subset of products gives you a host that handles only those products.
[Loading datasets](../../docs/loading-datasets.md) shows the processor API in
more detail.

## Main types

- **`IDatasetProcessor`**: a parsed dataset with rendering, picking, feature
  listing, metadata and validation.
- **`ILiveDatasetProcessor`**: a processor whose data changes after it's
  loaded, such as a feed polled on a timer. It raises `Changed` after
  updating, and the map session draws the dataset again.
- **`DynamicSourceProcessor`**: a processor over an `IDynamicFeatureSource`
  and its `IDynamicFeaturePortrayal`, such as the NDBC observations
  (`NdbcStationPortrayal`) or own-ship weather from NMEA
  (`OwnShipWeatherPortrayal`). It draws the source's features on one
  sub-layer, on the source's plane and priority; picks describe a feature
  through the source's `IDynamicFeatureDescriber`, or list its motion and
  attributes; and the source's changes are raised as `Changed`, as is setting
  another `Portrayal`. Pass the
  spec it reports as, such as `SpecName.Ndbc` or `SpecName.Nmea`. Disposing
  the processor unsubscribes from the source and leaves it running, unless
  it's created with `ownsSource: true`. It's an `IHostedDatasetProcessor`:
  `Start`, `IsActive` and `UpdateArea` reach a source that implements
  `IStartableDynamicSource`, `IPausableDynamicSource` or
  `IAreaFilteredDynamicSource`. For an `ITimeDependentDynamicSource`
  (`IsTimeDependent`), a render with a `RenderContext.PortrayalTime` draws
  `FeaturesAt` that time for the render's `RenderContext.MapId`, so two maps
  at two times, or showing two areas, each draw their own.
- **`SourceRegistration`** and **`SourceRegistry`**: data sources that
  aren't files. See [Sources that aren't files](#sources-that-arent-files).
- **`DatasetPipelineFactory`**: detects a file's product and creates its
  processor. See [Product detection](#product-detection).
- **`ExchangeSetLoader`**: reads an S-100 exchange-set catalogue and returns one
  processor per dataset.
- **`S100Products`** and **`ProductRegistration`**: the products a factory
  can create, and how each one is recognised.
- **`DatasetProcessorOwner`**: owns the processors loaded into a map. See
  [Processor lifetime](#processor-lifetime).
- **`MapPresentationState`** and **`MapDataset`**: renderer-neutral snapshots
  of a map's display settings and of each dataset on it. See
  [Map presentation](#map-presentation).
- **`ValidationRunner`**: runs any processor's validation for a host. See
  [Validation](#validation).
- The pick services in the `.Query` namespace and the dataset catalog in
  `.Catalog`. See [Pick services and dataset catalog](#pick-services-and-dataset-catalog).
- **`NetCdfWaterLevelConverter`**: converts NetCDF model water level to an
  S-104 dataset. See [Convert NetCDF water level to S-104](#convert-netcdf-water-level-to-s-104).
- **`NetCdfCurrentConverter`**: converts NetCDF model surface currents to an
  S-111 dataset. See [Convert NetCDF currents to S-111](#convert-netcdf-currents-to-s-111).

Some of these types, including `IDatasetProcessor`, `ILiveDatasetProcessor`,
`DatasetProcessorOwner`, `MapPresentationState`, `MapDataset` and the S-98
engine, are compiled into `EncDotNet.S100.Core` but use the
`EncDotNet.S100.Datasets.Pipelines` namespaces. `IMapPresentationController` is in `EncDotNet.S100.Maps`.

## Processors

| Processor | Product | Portrayal |
|---|---|---|
| `S101DatasetProcessor` | S-101, S-401 | Vector, Lua |
| `S102DatasetProcessor` | S-102 | Coverage, Lua |
| `S104DatasetProcessor` | S-104 | Coverage: SoundCharts station gauges and isolines |
| `S111DatasetProcessor` | S-111 | Coverage, arrow symbols |
| `S122DatasetProcessor` | S-122 | Vector, Lua |
| `S123DatasetProcessor` | S-123 | Vector, Lua; radio card pick section |
| `S124DatasetProcessor` | S-124 | Vector, XSLT |
| `S125DatasetProcessor` | S-125 | Vector, XSLT |
| `S127DatasetProcessor` | S-127 | Vector, Lua |
| `S128DatasetProcessor` | S-128 | Vector, XSLT |
| `S129DatasetProcessor` | S-129 | Vector, XSLT |
| `S131DatasetProcessor` | S-131 | Vector, Lua |
| `S201DatasetProcessor` | S-201 | Vector, XSLT |
| `S411DatasetProcessor` | S-411 | Vector, XSLT |
| `S412DatasetProcessor` | S-412 (draft) | Vector, XSLT; time-aware, drawing the warnings in force at the time step |
| `S421DatasetProcessor` | S-421 | Vector, XSLT |
| `S57DatasetProcessor` | S-57 | Translated to S-101 (maritime ENC) or S-401 (inland ENC), then drawn by the S-101 vector pipeline with that product's catalogues |
| `GribDatasetProcessor` | GRIB2 wind and wave grids: GFS, GFS-Wave, ECMWF (not S-100) | Coverage: SoundCharts weather styles (see [Weather grids](#weather-grids)) |
| `NetCdfDatasetProcessor` | NetCDF-CF wind and wave grids (not S-100) | Coverage: SoundCharts weather styles (see [Weather grids](#weather-grids)) |
| `CapDatasetProcessor` | CAP 1.2 marine weather warnings: CAP XML, Atom, NWS GeoJSON (not S-100) | Vector: SoundCharts CAP style (see [CAP weather warnings](#cap-weather-warnings)) |
| `TropicalCycloneDatasetProcessor` | Tropical cyclone advisories: NHC GIS shapefile zips (not S-100) | `TropicalCycloneStyle`, in code (see [Tropical cyclone advisories](#tropical-cyclone-advisories)) |
| `SurfaceAnalysisDatasetProcessor` | WPC coded surface bulletins (`CODSUS`): fronts, troughs and pressure centres, analysis and forecast (not S-100) | Vector: SoundCharts fronts style (`SurfaceAnalysisStyle`), one `weather.fronts` sub-layer on Other chart overlays at priority 92 |

`S101DatasetProcessor` handles S-401 inland ENCs when it's created with the
S-401 catalogues.

For the vector products, the Portrayal column names the engine the bundled
catalogue uses. The processor doesn't fix the engine: it runs whichever one the
catalogue's rule files declare (see
[Portrayal engine and profiles](#portrayal-engine-and-profiles)).

## Product detection

`DatasetPipelineFactory` asks each registered product to claim a file and
returns the matching processor. `DetectProductSpecFromSourceAsync(...)` runs the
same checks on a file in an asset source. Use it for exchange sets whose
catalogue has no machine-readable product identifier, such as JCOMM S-411
catalogues.

Each product describes its own detection. A `ProductRegistration` in
`S100Products` says both how to construct the processor and how to recognise
the product's files:

- A GML product matches on its namespace and `productIdentifier` through
  `MatchGml`, using a `GmlRootInfo` read once per document.
- An ISO 8211 product matches on its file envelope through `MatchIso8211`,
  using an `Iso8211RootInfo` read once per file.
- An HDF5 product (S-102, S-104, S-111) matches on the root
  `productSpecification` attribute through `MatchHdf5`, using an
  `Hdf5RootInfo`. A matcher can read other root attributes too, such as a
  NetCDF-4 file's CF `Conventions`.
- A format with a signature of its own (GRIB2, NetCDF-3, CAP) matches on the file's
  leading bytes and extension through `MatchBytes`, using a `DatasetHeader`.
- A product whose datasets can be a folder (a GRIB2 model run in hourly files)
  matches on the folder's path through `MatchFolder`. Only a folder is offered
  to it, and its processors then get the folder's path.

The factory reads the file's leading bytes once. It takes the encoding from the
extension (`.000`, `.h5`/`.hdf5`, `.gml`), or from the HDF5 signature when the
extension is something else, reads that encoding's envelope once and returns
the first registered product whose matcher accepts it. A file no envelope
matcher accepts goes to every `MatchBytes`, whatever its extension, so a NOMADS
GRIB filter download with no useful extension is still recognised. An
unclaimed `.000` file is S-101, as it has always been; any other unclaimed
file is unknown (`null`). In particular an HDF5 file that declares no product
is no longer treated as S-102. ISO 8211 update files (`.001`…) and XML
catalogues aren't sniffed, so they're never mistaken for datasets.

When detection returns `null`, `DescribeUnrecognizedDataset(path)` says why in
one sentence a host can show, or returns `null` when there's nothing more to
say. It tells apart an HDF5 file with no `productSpecification`, one naming a
product the registry doesn't have, and a `.h5` file that can't be read as HDF5
(possibly encrypted under S-100 Part 15, or damaged). `CreateProcessor`,
`S100Dataset.Open`, the CLI, MCP's `open_dataset` and the viewer all use it. The
sentence is a `LocalizableText`: `ToString()` gives the English.
S-100 Part 10c makes the attribute mandatory, and every real S-102 file
checked for #1092 carries it, so there's no S-102 shape probe (see
[Wind and wave data](../../docs/design/weather-sources.md), §3.2.1).
To open a file that omits it, name the product (`open_dataset`'s `spec`, or
an exchange set's catalogue).

To add a product, you add a registration; the factory doesn't change. The
product identifiers `MapProductIdentifierToSpec` accepts also come from the
registrations (`S100Products.All`).

### Product traits

A `ProductRegistration` also carries the traits hosts used to switch on spec
names for:

| Trait | Meaning | Read by |
|---|---|---|
| `IsS100` | `false` for a product that isn't S-100 (GRIB2, NetCDF, CAP) | MCP `list_specs` and the viewer's pick-report notice |
| `Portrayal` | `PortrayalBasis.Catalogue`, or `PortrayalBasis.Application("S-104 Ed 2.0.0")` for a portrayal drawn in code | `list_specs`, `describe_feature`, `s100 info`, the viewer's portrayal note |
| `PortrayalSpec` | The spec whose portrayal applies, when it isn't the product's own (`S-101` for S-57) | `ProductRegistry.PortrayalSpecFor` / `PortrayalSpecName` |
| `ReadMetadata` | Cheap path-based metadata reader | The viewer's Library probe (`CachingDatasetMetadataReader`) |
| `OpenData` | Opens the typed catalog payload | `LoadedDatasetProjector` |
| `DefaultPlanes` | Default S-98 plane per layer kind (`*` for any other) | `ProductRegistry.DisplayPlanes`, `DisplayPlaneAuthorityProvider` |
| `PickReportNotice` | A product's own not-for-navigation notice | `s100 identify` and `s100 info` |

`ProductRegistry.Default` is the process-wide registry, pre-loaded with every
built-in product: the S-100 products in `S100Products` and the weather formats
in `WeatherProducts` (`S100Products.CreateDefaultRegistry()`;
`AddAllS100Products()` and `AddWeatherProducts()` add one set each). The static conveniences, a factory built without a registry,
the viewer and the MCP tools read it, so a host adds a product by registering
it there once at start-up.

A product that isn't S-100 registers under one of the format names `SpecName`
accepts: `GRIB2`, `NetCDF` or `CAP`. Its edition is the format's version, such
as `GRIB2/2.0.0`, `NetCDF/4.0.0` or `CAP/1.2.0`.

Three products share the `.000` extension, so the envelope decides:

- **S-57** is recognised by the `DSPM` field in its Data Descriptive Record,
  which only S-57 has.
- **S-101** and **S-401** are recognised by the product identifier in the
  `PRSP` subfield of the `DSID` record (`INT.IHO.S-101.…` or
  `INT.IHO.S-401.…`).

An S-57 cell's `PRSP` is a small integer naming its S-57 product
specification: `1` for a maritime ENC, `10` for an inland ENC (IENC).
`Iso8211RootInfo.DeclaresS57ProductSpecification` tests it against the
`S57ProductSpecification` codes. An inland S-57 cell is still an S-57 cell and
keeps the `S-57` identity; the code only decides which catalogue portrays it
(see [Product identity and portrayal product](#product-identity-and-portrayal-product)).
A cell that declares no `PRSP`, or whose product isn't in the host's registry,
is treated as S-101. A host that registers only some products never gets a
processor it can't build.

## Weather grids

Weather model data isn't an S-100 product, but it's loaded, drawn, sampled and
picked like one (design note
[Wind and wave data](../../docs/design/weather-sources.md)).
`WeatherGridProcessorBase` is everything after a reader has produced a
`WeatherGridSet`; `GribDatasetProcessor` and `NetCdfDatasetProcessor` derive
from it and only open the file. It implements:

- **Drawing.** One `WeatherCoverageSource` per parameter group, drawn by the
  weather styles that are on by default (wave height fill, wind barbs) through
  `WeatherPortrayal`. Each style is a layer stack entry on its S-98 plane, and
  the overview level follows the viewport's cells per pixel.
- **Time.** `ITimeAwareDatasetProcessor`: the parameters' valid times;
  `TimeSemantics` of forecast steps (analysis steps when the file gives no
  reference time) drawn from the nearest step; and `ForecastRun`, the model
  from the file (`source`, `institution` or `title` for NetCDF; for GRIB2,
  NCEP's generating process, the file name or the centre) with its reference
  time.
- **Picks.** `GetCoverageInfo` samples every parameter at the nearest grid
  node and step. Its first attribute is "Weather model data, not for
  navigation.", then the model run and valid time, then each value: wave
  height in metres, wind speed in knots, directions in degrees ("from").
- **Sampling.** `ICoverageSampler` returns `CoverageFieldsSample`s whose fields
  carry their quantity and unit (`wave.hs` in `m`, `wind.speed` in `m/s` and
  `wind.speed.kn` in `kn`, directions in `deg`), and the catalog payload
  (`WeatherGridDatasetData`) does the same, so the MCP `sample` tool works
  with no MCP change.
- **Headless rendering.** `IHeadlessImageRenderer`, framed on the grid,
  with the sub-layers in S-98 order.
- **Metadata.** The cells' WGS-84 extent, EPSG:4326 and the time coverage.
- **Contents.** `Contents` lists what the file holds for `s100 info`: each
  parameter with its level and step count, whether it's used, and if not, why
  (not in the parameter table, another level or swell partition, a less
  preferred code), then what the reader left out (GRIB2 fields with an
  unsupported template such as CCSDS, on another grid or from an older
  run; NetCDF variables on other dimensions).

`WeatherProducts.Grib2` registers GRIB2 as `GRIB2/2.0.0`, not S-100, with an
application portrayal (`GRIB2`). `MatchBytes` claims a file that starts with a
GRIB edition 2 indicator section (`GRIB`, then 2 in octet 8) whatever its
extension, since GRIB2 has no reliable one: NCEP's files have none, and a NOMADS
GRIB filter download is named after the script (`filter_gfs_0p25.pl`). It
also claims a `.grb`, `.grb2`, `.grib2` or `.grib` file with `GRIB` anywhere
in its first kilobyte (after a WMO bulletin header, or GRIB edition 1, which
the reader then rejects by name). No S-100 encoding starts with `GRIB`, and the
envelope matchers run first, so it never claims an S-100 or NetCDF file.
`GribDatasetProcessor` reads the file with `GribWeatherDataset`
(`EncDotNet.S100.Datasets.Grib`): one file of many messages or several files
appended, steps in valid-time order whatever the message order, and a field
decoded only when its step is drawn or sampled. The file stays open until the
processor is disposed.

A folder holding one model run in several GRIB2 files (NOMADS and AWS publish
one per forecast hour) is one GRIB2 dataset. `MatchFolder` claims a folder that
holds GRIB2 files (`GribRunFolder`), and `GribDatasetProcessor` and
`ReadMetadata` read the files appended in name order, by path or from a
file-system asset source. A Library item that names a non-S-100 product
(`GRIB2`, `NetCDF`, `CAP`) is built with that registration when the source
can't be sniffed.

`WeatherProducts.NetCdf` registers NetCDF as `NetCDF/4.0.0` (NetCDF-4) or
`NetCDF/3.0.0` (NetCDF-3), not S-100, with an application portrayal
(`NetCDF-CF`). It claims a file that starts with `CDF\x01` or `CDF\x02`, an
HDF5 file whose root `Conventions` attribute names CF and which declares no
S-100 `productSpecification`, and an unclaimed HDF5 file named `.nc` or
`.nc4`. S-102, S-104 and S-111 claim only files whose `productSpecification`
names them, so the two never claim the same file.

## CAP weather warnings

`CapDatasetProcessor` draws CAP 1.2 marine weather warnings (design note
[Wind and wave data](../../docs/design/weather-sources.md) §6.1), read and
resolved by [`EncDotNet.S100.Datasets.Cap`](../EncDotNet.S100.Datasets.Cap/README.md):
one CAP alert, an Atom feed of them, or the NWS GeoJSON from
`api.weather.gov/alerts`. Each CAP area is one feature, outlined by its
polygons, its circles (64-vertex polygons) or the NWS marine zones its zone
codes name. It implements:

- **Time.** An area is drawn only while it's in force at the render context's
  `TimeStep`, by the rule S-124 warnings use (`WarningValidity`, in Core), and
  every area is drawn with no time step. `ITimeAwareDatasetProcessor` reports
  the instants the set in force changes (each start, and the tick after each
  end) held until the next one (`TimeStepSelection.AtOrBefore`), so the
  timeline redraws it exactly when a warning starts or ends.
- **Drawing.** `IVectorPortrayalSource` and `IHeadlessImageRenderer`: one
  sub-layer, `cap.warnings`, on the `CautionsAndWarnings` plane at priority
  10, above S-124, drawn by `CapStyle` (hatching and outlines by severity, the
  event as a label).
- **Picks.** The notice "Weather warning (CAP), not an S-100 product and not
  for navigation.", then the headline, event, severity, urgency, certainty,
  times, sender, area, zones and zone codes not found, description,
  instruction and identifier. A pick on a render
  (`DrawnFeatures`) only finds the areas in force at its time.
- **Metadata** and the catalog payload (`CapDatasetData`): the areas' extent
  and the warnings' time coverage. `Warnings` lists every area for
  `s100 info`, including zone codes the zone layer doesn't have.

CAP alerts aren't navigational warnings: `GetNavigationalWarnings` is empty,
so the viewer's Navigational warnings panel doesn't list them.

`WeatherProducts.Cap` registers CAP as `CAP/1.2.0`, not S-100, with an
application portrayal (`CAP 1.2`). `MatchBytes` claims, whatever the
extension, XML whose root is a CAP `alert` or an Atom `feed` declaring the CAP
namespace, and JSON from `api.weather.gov` naming an alert; `MatchGml` claims
the same roots when an exchange set's `.xml` is read as GML. An S-100 GML
dataset has a `DataSet` root, so CAP never claims S-124, and other GeoJSON
isn't claimed.

## Tropical cyclone advisories

`TropicalCycloneDatasetProcessor` loads a tropical cyclone advisory from the
National Hurricane Center's GIS shapefile zips, read by
[`EncDotNet.S100.Datasets.TropicalCyclones`](../EncDotNet.S100.Datasets.TropicalCyclones/README.md).
The dataset is the advisory's forecast zip (`al092022_5day_020.zip`), read
with the wind radii (`al092022_fcst_020.zip`) and best track
(`al092022_best_track.zip`) zips when they're beside it. It can also be a
folder holding one storm's zips, in which case the latest advisory is read.
Through an `IAssetSource`, the sibling zips are looked for beside the forecast
zip in the source.

The processor gives `Advisory`, the `TropicalCycloneAdvisory` model, and
`Metadata`: the extent of the cone, tracks and forecast radii, and the time
from the first past-track point to the last forecast point. The catalog
payload is `TropicalCycloneDatasetData`.

It draws the advisory with `TropicalCycloneStyle` from
[`EncDotNet.S100.Datasets.Weather`](../EncDotNet.S100.Datasets.Weather/README.md#tropical-cyclones)
as two sub-layers: the cone and wind radii fills (`weather.tc.areas`) on the
On-demand surface plane at priority 10, and the lines, symbols and labels
(`weather.tc.track`) on the Other chart overlays plane at priority 95, each
with its legend. Labels are written in `RenderContext.DisplayTimeZone` (UTC
when it's unset) and the current culture.

The processor is an `ITimeAwareDatasetProcessor` with
`TimeStepSelection.Continuous`: its `AvailableTimes` are the forecast points,
the steps a host's ‹ › move between, but any time from the first best-track
point (the `Validity` before tau 0) to the last forecast point draws. The
cone, tracks and forecast points always draw; the storm and its wind radii
are drawn at `RenderContext.TimeStep`, through
`TropicalCycloneAdvisory.StormAt`: on a forecast point as it is, between
two estimated (a dashed ring and "est." in the label), before the advisory
on the best track, and outside the track and forecast not at all. Without a
time step they're at the advisory's first forecast point. `IssueTime` is
the advisory's, `NextIssueTime` NHC's next regular advisory, and
`TimelineLabel` and `TimelineDetail` name the storm's lane (`IAN`,
`adv 20`).

Each drawn part is a feature: the storm (its id is the ATCF id, such as
`AL092022`), the cone and its two parts, both tracks, every forecast and
best-track point, and the radii (`AL092022 +24h`, `AL092022 34 kt`). Every
part reports the storm when it's picked, with the same `FeatureRef`, class and
attributes, and a **Picked part** row naming the part. `HitTestFeatures` gives
one hit per storm, on the part nearest the pick. The attributes are the
not-for-navigation notice, the storm's name, the advisory, its issue time, the
next advisory due (the next of 03, 09, 15 and 21 UTC); after a portrayal
with a time step, the **At view time** row and its **Basis** (on a forecast
point, estimated between two, or the best track), or "Beyond the forecast"
or "Before the track"; the position, wind, pressure and movement of the
storm drawn, the part picked, the 64, 50 and 34 knot radii by
quadrant, and NHC's caution about the cone. `FeatureAccessor` lists the parts
for the catalog's identify and pick.

`WeatherProducts.TropicalCyclone` registers the format as `TC/1.0.0`, not
S-100, with an application portrayal (`NHC tropical cyclone GIS data`).
`MatchBytes` claims a zip whose first entry is a layer of an NHC forecast zip,
whatever the file is called, and `MatchFolder` claims a folder of NHC forecast
zips for one storm. The wind radii and best track zips aren't claimed on their
own.

## Convert NetCDF water level to S-104

`NetCdfWaterLevelConverter` (namespace `.Conversion`) turns water level on a
regular latitude/longitude grid in a NetCDF-CF model file into an S-104
Edition 2.0.0 regular-grid dataset (data coding format 2), ready for
`S104GriddedWriter`. `s100 s104 convert` is a thin caller of it, and any other
host can call it the same way
([#1845](https://github.com/philliphoff/EncDotNet.S100/issues/1845)).

```csharp
using EncDotNet.S100.Datasets.NetCdf;
using EncDotNet.S100.Datasets.Pipelines.Conversion;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Pipelines;

using var grid = NetCdfWaterLevelGrid.Open("zos.nc");
var result = NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions
{
    VerticalDatum = 3, // mean sea level: what the file's heights are relative to
    Bounds = new BoundingBox(50.0, -1.5, 50.5, -1.0),
    Step = TimeSpan.FromHours(1),
    SourceName = "zos.nc",
});

PureHdfWriter.Write(S104GriddedWriter.Encode(result.Dataset), "104ZZ00ZOS.h5");
Console.WriteLine($"{result.Times.Count} steps, issued {result.IssueTime:u} ({result.IssueTimeSource})");
```

- **Datum.** `VerticalDatum` is required and written as given (S-104
  Table 12-1, `verticalDatum`). The converter never guesses it. Without
  `DatumOffset` the heights are the file's values in metres, so
  `VerticalDatum` must be the file's own datum. `DatumOffset` (metres,
  default 0) is the height of the file's datum above `VerticalDatum`,
  negative when it lies below: each height written is the file's height plus
  the offset (mean sea level 1.2 m above LAT: `VerticalDatum = 23`,
  `DatumOffset = 1.2`). Missing heights stay missing, and trends come from
  the unshifted heights, so they don't change. The offset must be finite and
  at most `S104ConversionOptions.MaxDatumOffset` (20 m) either way; a larger
  one is almost certainly in the wrong units. A non-zero offset is recorded in
  `methodWaterLevelProduct` (Table 12-2), as S-104 has no attribute for it.
  `DatumOffsetGrid` (below) is an offset that varies over the area.
- **Gridded datum offset.** `DatumOffsetGrid` is a regular latitude/longitude
  grid of offsets in metres with the same sign convention as `DatumOffset`,
  such as a separation grid of mean sea level above LAT.
  `DatumOffsetGrid.Open(path, variableName)` reads one from a NetCDF-CF file
  (`NetCdfDatumOffsetGrid`: length units converted to metres, fill values
  missing, longitudes normalised) and names the file, without its folder, in
  `SourceName`; the constructor takes any `GridMetadata` and offsets.
  `TrySample` interpolates bilinearly, comparing longitudes modulo 360°. Set
  it as `S104ConversionOptions.DatumOffsetGrid` (not with a non-zero
  `DatumOffset`) and the converter adds the offset sampled at each node
  written, on a regular grid and when regridded. It's strict on write: a node
  written with a height outside the grid or next to a missing offset throws
  `GridConversionException` with `DatumOffsetUnavailable`, giving the count
  and the first node, and an offset over `MaxDatumOffset` either way throws
  with `DatumOffsetOutOfRange`; nothing is extrapolated or skipped. Fill
  nodes need no offset and trends don't change. `methodWaterLevelProduct`
  names the source and variable, the bilinear interpolation and the range
  applied, which `S104ConversionResult.DatumOffsets` also gives.

```csharp
var offsets = DatumOffsetGrid.Open("msl_above_lat.nc");
var result = NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions
{
    VerticalDatum = 23, // LAT
    DatumOffsetGrid = offsets,
});
Console.WriteLine($"Offsets {result.DatumOffsets?.Minimum:0.###} to {result.DatumOffsets?.Maximum:0.###} m");
```

- **Times.** `From` and `To` (UTC; a time of unspecified kind is read as
  UTC) limit the times, and `Step` keeps one every step from the first, as a
  multiple of the file's step. Without `Step` the times kept must be evenly
  spaced. S-104 needs a step of whole seconds, at most 65,535.
- **Area.** `Bounds` keeps the grid nodes in a WGS-84 box.
- **Trends.** Each node's trend comes from `S104WaterLevelTrends.FromNeighbours`
  with the file's own neighbouring times, also those outside `From`/`To` or
  between the times `Step` picks. `TrendThreshold` (default 0.2 m/h) is the
  `waterLevelTrendThreshold`; `trendInterval` is 60 minutes.
- **Metadata.** `DataDynamicity` defaults to 5 (hydrodynamic forecast); 4 is
  refused. The issue time is `IssueTime`, else the file's
  `forecast_reference_time`, `date_issued` or `date_created`, else now
  (`TimeProvider`); `IssueTimeSource` says which. `methodWaterLevelProduct`
  starts with `MethodPrefix`, names the model, `SourceName`, the variable and
  `ConvertedBy` (with any regridding and datum offset), and says the dataset isn't an official product and isn't for
  navigation.

`S104ConversionResult` carries the dataset, the issue time and its source,
the times kept and their `Step`, and the `Grid` of the nodes kept.

Errors:

| Exception | When |
|---|---|
| `ArgumentException` | An option is out of range: an unknown vertical datum code, a datum offset that isn't finite or is over 20 m either way, a non-zero datum offset with a datum offset grid, a data dynamicity other than 1, 2, 3 or 5, a negative trend threshold, a step that isn't positive, or a time range or box the wrong way round. |
| `GridConversionException` | The times or area hold nothing, the times are uneven or out of order, the step can't be kept or written, every height kept is missing, or a node written has no offset in the datum offset grid or one over 20 m either way. `Error` says which. The message names what to change in the options' terms; `Detail`, `SuggestedStep` and `Bounds` let a host word it with its own option names, as `s100 s104 convert` does. |

Grids the reader can't handle (projected, several levels, a mesh without
connectivity) fail earlier, in `NetCdfWaterLevelGrid`, with
`UnsupportedGridException` or `NotSupportedException`. S-104 Edition 2.0.0
allows only data coding format 2, a regular grid (Table 10-1, Table 12-2), so
a curvilinear grid or mesh is converted only when the grid is opened with a
regrid cell size (`NetCdfWaterLevelGridOptions.RegridCellSize`); without one
it throws `RegridRequiredException`. A regridded grid converts like any other:
the heights, and so the trends, are the interpolated ones, and
`methodWaterLevelProduct` adds how they were interpolated and the cell size.
S-104 has no attribute for how a producer made its grid (`interpolationType`,
Table 12-2 row 13, is for readers and allows only nearest neighbour), so
`methodWaterLevelProduct` (row 8) is where it's said.

The time selection, cropping and issue-time rules are shared, internally,
with `NetCdfCurrentConverter`.

## Convert NetCDF currents to S-111

`NetCdfCurrentConverter` (namespace `.Conversion`) turns surface currents
read by `NetCdfCurrentGrid` into an S-111 Edition 2.0.0 dataset: a regular
latitude/longitude grid into data coding format 2 (regular grid), for
`S111GriddedWriter`; a curvilinear grid or an unstructured mesh into data
coding format 3 (ungeorectified grid) at the model's own points, for
`S111UngeorectifiedGridWriter`. S-111 defines format 3 for ungeorectified
grids, curvilinear and triangular grids among them, and point sets (clause
3, Table 10-1), so nothing is interpolated. `s100 s111 convert` is a thin
caller of it
([#1845](https://github.com/philliphoff/EncDotNet.S100/issues/1845)).

```csharp
using EncDotNet.S100.Datasets.NetCdf;
using EncDotNet.S100.Datasets.Pipelines.Conversion;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Pipelines;

// The level: the shallowest z-level, or the one Depth names (metres below the surface).
using var grid = NetCdfCurrentGrid.Open("uv.nc", new NetCdfCurrentGridOptions { Depth = 0 });
var result = NetCdfCurrentConverter.Convert(grid, new S111ConversionOptions
{
    Bounds = new BoundingBox(50.0, -1.5, 50.5, -1.0),
    Step = TimeSpan.FromHours(1),
    SourceName = "uv.nc",
});

// Encode picks the writer for the data coding format: 2 for a regular grid, 3 for points.
PureHdfWriter.Write(result.Encode(), "111ZZ00UV.h5");
Console.WriteLine($"Format {result.DataCodingFormat}, {result.NodeCount} nodes, {result.Times.Count} steps at {result.Depth} m, issued {result.IssueTime:u} ({result.IssueTimeSource})");
```

- **Values.** Speeds in knots, rounded to 0.01 kn, and directions in degrees
  true toward which the current flows, rounded to 0.1° (a direction that
  rounds to 360 is 0), as S-111 Annex A gives them. Missing nodes stay NaN,
  which the writer stores as the fill value.
- **Level.** The grid's `Depth`. When the file doesn't give it and no `Depth`
  option was set, the converter throws `GridConversionException` with
  `UnknownDepth`. The dataset has `depthTypeIndex` 1, `surfaceCurrentDepth`
  as the negated depth (an upward axis) and `verticalDatum` 48, sea surface
  (Table 12-1, Table 12-11). S-111 has no vertical datum for the values
  themselves; this one says where the depth is measured from.
- **Times and area.** As for S-104: `From`, `To`, `Step` and `Bounds`, with
  the same rules and the same 65,535-second limit. On a curvilinear grid or
  mesh, `Bounds` keeps the points inside the box (edges included); a box with
  none throws `GridConversionException` with `NoNodeInBounds`, giving the
  points' extent.
- **Points.** In format 3, each point kept is a node of
  `Positioning/geometryValues`, in the reader's order, and every node has a
  value at every time kept (S-111 §10.2.2.5, §10.2.2.6, Table 10-5). A point
  missing at every time kept, such as land, is left out; a set of points
  wider than 180° of longitude throws `UnsupportedGridException`. The
  `methodCurrentsProduct` says the points weren't interpolated, and whether
  u and v were averaged from staggered points and turned by the grid angle.
- **Metadata.** `DataDynamicity` defaults to 5 (hydrodynamic forecast) and
  can be 1 to 10; S-111 keeps 4 (hindcast). The issue time comes from the
  same places as for S-104. `methodCurrentsProduct` starts with
  `MethodPrefix`, names the model, `SourceName`, the variables and their
  standard names, the level and `ConvertedBy`, and says the dataset isn't an
  official product and isn't for navigation.

`S111ConversionResult` carries the dataset (`S111DatasetData`: a
`GriddedCoverage` or a `StationSeries`), its `DataCodingFormat` and the
file's `Geometry`, `Encode()`, the issue time and its source, the times kept
and their `Step`, the `Grid` of the nodes kept (null for format 3), the
`NodeCount`, the `Depth` and the `SurfaceCurrentDepth` written. Option errors throw `ArgumentException`; selection errors throw
`GridConversionException` as above, plus `UnknownDepth`. Grids, variables
and levels the reader can't handle fail earlier, in `NetCdfCurrentGrid`.

## Sources that aren't files

A live feed or a polled web service is configured rather than detected, so
it's a `SourceRegistration` rather than a `ProductRegistration`: an id, a
display name, the spec it reports as, an options record, when a host runs it
(`SourceActivation`), and a `Create` that builds its processor from a
`SourceCreationContext` (the saved options, loggers, a clock and an HTTP
client factory). `SourceRegistry.Default` holds the built-in sources in
`S100Sources`: `ndbc.realtime` (NDBC observations) and `nmea.weather`
(own-ship weather, whose `NmeaWeatherSourceSettings.Input` names the NMEA
input).

```csharp
await using var processor = (IHostedDatasetProcessor)SourceRegistry.Default.Create(
    S100Sources.NdbcObservationsId,
    new SourceCreationContext { CreateHttpClient = () => myHardenedClient });

processor.UpdateArea(new GeographicBounds(-71.5, 40.5, -69.5, 43.0));
processor.Start();
// Picks, headless rendering and the map session work as for a file dataset.
```

The processor owns its source: disposing it stops the source and disposes
the HTTP client. A host pauses a source outside its activation range
(`SourceActivation.BelowViewportSpan(degrees).IsActiveFor(viewport)`) by
setting `IsActive` to `false`. Register your own sources with
`SourceRegistry.Register` at start-up.

Mark an option that holds a key with `[Secret(EnvironmentVariable = "…")]`,
and read it in `Create` with `context.ResolveSecret(options.ApiKey,
"MY_FEED_KEY")`: the environment variable first, then the host's secret
store when the option holds a `sc-secret:` reference (`SecretReference`),
then the option's plain value. SoundCharts passes its secret store as
`ReadSecret`; `s100` and the MCP server use environment variables only.

A registration's name, description and option labels are English. To show a
built-in source in another language, pass each of them to `SourceText.Of` and
call `GetText` on the result; any other text comes back unchanged:

```csharp
var name = SourceText.Of(S100Sources.NdbcObservations.DisplayName)
    .GetText(CultureInfo.GetCultureInfo("de"));
```

## Validation rule titles

A rule's `Description` is its title, in English. `RuleTitles.Of` gives it as a
text to show in another language, from `Validation/RuleTitles.resx`:

```csharp
foreach (var rule in report.Rules)
    Console.WriteLine($"{rule.RuleId}: {RuleTitles.Of(rule).GetText(CultureInfo.GetCultureInfo("de"))}");
```

After adding a rule or changing its description, update the file:

```bash
S100_UPDATE_RULE_TITLES=1 dotnet test tests/EncDotNet.S100.Pipelines.Tests
```

`RuleTitlesTests` fails when a rule in any of the libraries has no description,
or when the file doesn't match.

## Validation messages

A finding's `Message` is in English. `FindingMessages.Of` gives it as a text to
show in another language, from `Validation/FindingMessages.resx`:

```csharp
foreach (var finding in report.Findings)
    Console.WriteLine($"{finding.RuleId}: {FindingMessages.Of(finding).GetText(CultureInfo.GetCultureInfo("de"))}");
```

A rule writes its message in English as a `ValidationMessage`, and the file is
looked up by that sentence. Every rule in the libraries does; a finding of a rule
of your own comes back in English. A `ValidationMessage` can be a value of
another, such as a record's name, or one of a list, and is translated with it.
`FindingMessages.Of` also takes a `ValidationMessage` that isn't in a finding,
such as `AxisOrderAssessment.BuildMessage()`. After adding or changing a message,
update the file, then say in the comment of a new entry what each value is:

```bash
S100_UPDATE_FINDING_MESSAGES=1 dotnet test tests/EncDotNet.S100.Pipelines.Tests
```

`FindingMessagesTests` reads the sentences from the compiled libraries and fails
when the file doesn't match them, or when a value has no explanation.

## Processor lifetime

`DatasetProcessorOwner` owns the processors loaded into a map, independent of
any renderer or UI framework. It's keyed by a host-stable `MapDatasetId`. It
rejects a duplicate ID without taking ownership of the rejected processor.
While a render or other operation holds a `DatasetProcessorLease`, removing
the processor doesn't dispose it until the lease is released. Disposing the
owner retires every processor and disposes each `IDisposable` processor
exactly once. Layer rendering, S-98 composition, time registration and
refreshing the display are outside its scope.

## Dataset metadata

`IDatasetProcessor.Metadata` is a `DatasetMetadata`: the declared product,
geographic extent, horizontal CRS, display scale window and time coverage. It's
derived from the dataset the processor has already parsed, not from a second
read of the file. Use it to frame a view, register a layer, show an
out-of-scale indicator or decide visibility.

Each processor calculates the value once:

- GML processors calculate the raw WGS 84 envelope in one pass over the
  features, shared with the padded render extent (`ComputeGeographicExtent`),
  so later renders don't walk every coordinate again.
- HDF5 processors (S-102, S-104, S-111) take the extent and CRS from the
  georeferencing the coverage source has already read, without reading the
  values again. A grid's extent is its cells, half a spacing past the outer
  grid points (`GridMetadata.CellExtent`), as for weather grids. S-104 and S-111 station series (format 8) use the union of
  their station positions.

The default interface implementation carries only `Spec`, so a processor that
can't supply an extent cheaply still compiles.

## Declared edition check

Every processor sets `IDatasetProcessor.Spec` to the product specification
edition the dataset declares: the HDF5 `productSpecification` root attribute,
the S-101 `ProductSpecificationEdition`, or the GML `productEdition`.
`IDatasetProcessor.VersionAssessment` (`SpecVersionAssessment?`) compares that
edition with the editions this library supports for the product, using
`SupportedSpecEditions.Assess(...)`.

`SupportedSpecEditions` lists product specification editions, not catalogue
versions. A feature or portrayal catalogue declares only its own version, not
the product edition it targets, so the supported editions are listed in code.
When the declared edition differs in a way that may affect rendering,
`VersionAssessment.IsWarning` is `true`. `s100 info`, `s100 render` and the
SoundCharts dataset list show the warning without blocking.

## Catalogue editions

Every product's catalogues are bundled per edition
(`content/<SXXX>/<edition>/{fc,pc}` in `EncDotNet.S100.Specifications`), and
every processor whose product has a bundled catalogue chooses its edition
through `CatalogueEditions.Select`: S-101, S-401, the GML products (S-122,
S-123, S-124, S-125, S-127, S-128, S-129, S-131, S-201, S-411, S-412, S-421), S-102
and S-111. When a product is bundled at more than one edition (today, S-101
2.0.0 and 2.1.0), `CatalogueEditions` chooses which edition draws each chart
from a per-product `CatalogueEditionPolicy`:

| Policy | Text form | Draws a chart with |
|---|---|---|
| `CatalogueEditionPolicy.Latest` (default) | `latest` | The newest bundled edition. Older charts are converted forward. |
| `CatalogueEditionPolicy.MatchChart` | `match` | The bundled edition of the chart's own major.minor (a 2.0.1 chart uses 2.0.0). The newest when that isn't bundled or the chart declares no edition. |
| `CatalogueEditionPolicy.Pin(version)` | `2.0.0` | That edition, as-is: a newer chart isn't converted backward. The newest when the version isn't bundled. |

```csharp
var features = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
var portrayals = new PortrayalCatalogueManager();
portrayals.SetSource("S-101", Specification.CreatePortrayalCatalogueSource("S-101"));

var editions = new CatalogueEditions(features, portrayals);
editions.SetPolicy("S-101", CatalogueEditionPolicy.Pin(new SpecVersion(2, 0, 0)));

var factory = new DatasetPipelineFactory(
    portrayals,
    LuaEngineFactory.Create(LuaEngineKinds.Default),
    new ProjNetCrsTransformFactory(),
    features,
    new DisplayPlaneAuthorityProvider(),
    catalogueEditions: editions);

var processor = factory.CreateProcessor("101AA00DS0001.000");
```

- The managers' unversioned slot (`SpecRef("S-101", default)`) keeps the
  catalogue the host registered: the latest bundled edition or a custom one.
  The `CatalogueEditions` constructor registers each older bundled edition in
  its own slot (`SpecRef("S-101", 2.0.0)`), unopened until a chart needs it.
- A host that registers a custom feature or portrayal catalogue calls
  `SetOverride`; that kind then always draws, whatever the policy.
- `SetPolicy` raises `PolicyChanged` when the policy changes; reopen the
  product's charts to draw them again.
- `SetPolicy(policy)` without a product sets it for every product in
  `CatalogueEditions.VersionedProducts` (those bundled at more than one
  edition), as `s100 --catalogue-version` does.
- `ICatalogueEditionProcessor.CatalogueEdition` (`CatalogueEditionChoice`),
  implemented by each of those processors, says which edition draws the
  chart, the edition it declares, why (`CatalogueEditionReason`), and whether
  it was converted forward (`IsConverted`) or is drawn with an older edition
  than it was made for (`IsOlderThanChart`). A product bundled at one edition
  has nothing to choose: its choice is `NotVersioned` with no `Edition`, and
  it draws from the unversioned slot as before.
- `CatalogueEditions` chooses from the bundled editions
  (`CatalogueEditionBundle.Bundled`). A host can pass its own list, for
  example to add an edition it installed: each `CatalogueEditionBundle` names
  the product, the edition and functions that open its feature and portrayal
  catalogue folders. `GetEditions(product)` lists what an instance chooses
  from.
- The portrayal cache key of each chart names the content hashes of the
  feature and portrayal catalogues that draw it, so a pin, a policy change or
  a custom catalogue never reuses a tile drawn with another edition: the
  S-101 instruction cache key, and `VectorPortrayalResult.ContentScope` for
  S-101, S-57, S-131 and the XSLT GML products.
- `S101DatasetProcessor.ValuesNotInEdition` counts, for a converted chart,
  the attribute values its own edition defines and the drawing edition
  doesn't, such as `categoryOfRestrictedArea` 21, which FC 2.1.0 removed. The
  portrayal leaves them out; the pick report keeps each as a row marked
  `PickAttribute.IsNotInEdition`. It is counted on first read, over every
  feature and information record, and is 0 for a chart that isn't converted.
- Without a `CatalogueEditions` every chart is drawn with the latest edition,
  as before.
- S-57 cells don't follow the policy. The translation produces the latest
  S-101 edition's feature types (`SWPARE` becomes `HighConfidenceDepthArea`),
  so that edition always draws them; `S57DatasetProcessor.DrawnWithEdition`
  names it, or is `null` for an inland cell drawn with S-401, which is bundled
  at one edition.
- Validation doesn't follow the policy. A chart is checked against the
  feature catalogue of its own edition, the bundled one with the same
  major.minor (`CatalogueEditions.ValidationFeatureCatalogue` and
  `ValidationDecoder`), so a converted 2.0 cell isn't faulted for classes
  2.1.0 renamed.

The choice itself is `CatalogueEditionChoice.Resolve(policy, bundled,
declared)` in `EncDotNet.S100.Core`, for hosts that need to show it without
opening a chart.

## Product identity and portrayal product

`IDatasetProcessor.Spec` is the dataset's product identity: what it is. Use it
for labels, validation, links to the specification and the edition check.
`IDatasetProcessor.PortrayalSpec` is the product whose feature catalogue,
portrayal catalogue and ECDIS display conventions process and draw the
dataset. The two are the same for every native S-100 product. They differ only
for S-57 cells, which keep the identity `S-57` while acting as the product
they're translated into.

The S-57 registration names its portrayal product in its `PortrayalSpec`
trait (`S-101`). `ProductRegistry.PortrayalSpecFor(SpecRef)` and
`PortrayalSpecName(string)` read that trait for a caller that has only the
product spec. The default `IDatasetProcessor.PortrayalSpec` is the processor's
own `Spec`; `S57DatasetProcessor` overrides it.

An inland S-57 cell (`DSID`/`PRSP` = 10) is translated into S-401 and drawn
with the S-401 catalogues, so `S57DatasetProcessor` sets `PortrayalSpec` per
cell. If the host has no S-401 portrayal catalogue, it uses S-101, so a host
that registers only S-101 still loads inland cells.

When you resolve a catalogue, store viewing-group or display-category state, or
choose a display mode, use the processor's `PortrayalSpec`. The string mapping
is only a default before the dataset loads: SoundCharts' `DatasetEntry.PortrayalSpec`
starts from it and is corrected when the processor loads. When you label or
validate a dataset, use `Spec`.

Catalog entries follow the same rule. A `LoadedDataset` for an S-57 cell
reports `Spec` `S-57`, whether `LoadedDatasetProjector` creates it from the
loaded `S57DatasetProcessor` or from the cell's bytes, even though its payload
is an `S101DatasetData`. From bytes, the projector reads the cell with the S-57
reader and translates it into the product the cell declares (S-101, or S-401
for an inland ENC), as the processor does. It never opens S-57 bytes with
`S101Dataset.Open`. It has no portrayal catalogues, so it doesn't fall back to
S-101 when S-401 is missing.

## Portrayal engine and profiles

Every vector product (S-101, S-401, S-57 and the GML products) opens its
portrayal catalogue as a `VectorPortrayalCatalogue` (in
`EncDotNet.S100.Portrayals`) and picks the engine from the catalogue, not from
the product:

- `PortrayalEngineSelector` reads each rule file's `fileFormat` (S-100 Part 9
  §9-13.3.31, case-insensitive). All `lua` runs the Lua engine (Part 9a), all
  `xslt` the XSLT engine (Part 9). A catalogue that mixes them fails to load
  with a `PortrayalCatalogueLoadException`: Part 9a replaces the XSLT rules
  rather than adding to them (§9a-10, §9a-13).
- It runs exactly one entry rule: the product's default entry rule, else the
  top-level rule with id `main` or `mainRule`, else the only top-level rule.
  A catalogue with several top-level rules and none of these fails to load,
  and the message lists the candidates.

`ProductRegistration.PortrayalProfile` carries what a product adds to that.
`PortrayalProfile.Default` has no default entry rule, no workarounds and the
shared context-parameter table (`LuaContextParameterBindings.All`, keyed by the
parameter id the catalogue declares). `PortrayalProfiles` holds the
products that differ:

| Profile | Adds |
|---|---|
| `PortrayalProfiles.S101`, `S401`, `S57` | `S101PortrayalWorkarounds.All` (feature-name and span-clearance preludes, the two S-401 preludes, legacy feature names, `SAFCON` labels). |
| `PortrayalProfiles.S123` | `S123PortrayalWorkarounds.ViewingGroupLayer` (an overlay of `portrayal_catalogue.xml` that adds the viewing groups the rules draw in to the catalogue's single layer, so every display mode shows S-123). |
| `PortrayalProfiles.S125` | `S125PortrayalWorkarounds.AidsPass` for the supplemental S-101 Lua pass over the aids. |
| `PortrayalProfiles.S128` | `S128PortrayalWorkarounds.OutlineOnly` (the `outlineOnly.xsl` adapter on `main`). |
| `PortrayalProfiles.S201` | Entry rule `main_PaperChart`; `S201PortrayalWorkarounds.ListedValueCodes` wraps the data view in `S201ListedValueDataView` (listed-value labels as FC codes, IALA-A shape and colour defaults). |
| `PortrayalProfiles.S411` | `S411PortrayalWorkarounds.All` (the source GML as XSLT input, and the `Adapter/main.xsl` substitute for `mainRule`). |
| `PortrayalProfiles.S412` | `S412PortrayalWorkarounds.WaveHeightRule` (serves the corrected significant wave height rule). |
| `PortrayalProfiles.S421` | Entry rule `main_Simplified`. |

### Portrayal workarounds

A portrayal workaround (`PortrayalWorkaround` in `EncDotNet.S100.Portrayals`)
records a defect in an upstream catalogue and how the library works around it,
so the catalogue files stay byte-identical. It has an id, the reason, the
upstream issue, a scope (`CatalogueMatch`: products and, optionally, engine),
the editions it was tested against, and one hook:

| Hook | Type | What it does |
|---|---|---|
| H0 input form | `InputFormHook` | Replaces the FeatureXML (S-100 Part 9 §9-7) the XSLT rules read, for example with the source GML. |
| H1 catalogue overlay | `CatalogueOverlayHook` | Serves replacement or extra XSLT rule files over the catalogue, optionally as a rule id's entry file, or replaces the viewing groups, layers and display modes of `portrayal_catalogue.xml` (Part 9 §9-13.3.12 to §9-13.3.18) for either engine. |
| H2 engine prelude | `EnginePreludeHook` | Runs a Lua script after the rules load (Part 9a). |
| H3 data-view decorator | `DataViewDecoratorHook` | Wraps the `IPortrayalDataView` both engines read. |
| H4 context-parameter override | `ContextParameterOverrideHook` | Replaces the binding of a declared context parameter (Part 9 §9-13.3.22). |
| H5 instruction transform | `InstructionTransformHook` | Rewrites the drawing instructions the rules emit. |

A hook can carry a defect check. `PortrayalProfile.MatchWorkaroundsAsync`
matches the profile's workarounds once per catalogue load: a workaround in
scope whose check finds the defect (or that has no load-time check) is
`Applied`; otherwise it is `DefectAbsent`, `OutOfScope` or, when the check
throws, `CheckFailed`. The result is a `PortrayalWorkaroundSet`; its overlay is
applied to the catalogue and its `Key` (the applied ids) is part of the
processor's content scope, so instruction caches don't mix output with and
without a workaround. Every outcome except `OutOfScope` is logged through
`Trace` and an `Activity` event, and counted on
`s100.portrayal.workaround.count`. Processors implement
`IPortrayalWorkaroundSource`, which the viewer's dataset inspector and the MCP
`select_dataset` tool read.

Hosts that list a product's viewing groups or display modes without a
dataset read the same overlaid document through the effective catalogue:
construct `PortrayalCatalogueManager` with
`ProductRegistry.ResolveEffectiveCatalogueAsync`, then call
`GetEffectiveCatalogueAsync(spec)`. The registry picks the profile of the
product registered under the catalogue's spec (`PortrayalProfileFor`), and
`PortrayalProfile.ResolveEffectiveCatalogueAsync` opens the catalogue, calls
`MatchWorkaroundsAsync` and keeps `VectorPortrayalCatalogue.Document`, as a
processor does. SoundCharts' Display controls, Text toolbar and Chart
reference, and `s100 reference export`, use it.

Two former product-specific fixes are now catalogue defaults: rule includes
resolve case-insensitively and from the catalogue's sub-folders
(`IAssetSource.FindPathIgnoringCase`), and includes not listed in the
catalogue fall back to the rule folder.

`VectorDatasetProcessor<TFeature>` is the base class of the GML processors.
Both engines read one `GmlPortrayalDataView` of the dataset, built once per
catalogue and wrapped by the matched H3 decorators. For each render the
processor leaves out the features `GetUndrawnFeatures` names (S-124 hidden
parts, S-412 warnings not in force) with a `FilteredPortrayalDataView`, so
neither engine's rules see them. It then runs `XsltRuleExecutor` over the
Part 9 FeatureXML that Core's `FeatureXmlWriter` writes from the view (or the
input an H0 workaround supplies, such as S-411's source GML through
`SourceDocumentFeatureXmlSource`), or `LuaRuleExecutor` with the Part 13 host
over the same view with the H2 preludes and H4 bindings, whichever the
catalogue selects. H5 transforms run on either engine's output. Lua needs the
`ILuaEngine` and the product's feature catalogue. Other product behaviour stays
on the processor: S-125's supplemental S-101 Lua pass for the aids, and
S-101's anchor provider and alert sessions, which need a Lua catalogue. S-101
and S-57 given an XSLT catalogue write FeatureXML from `S101PortrayalDataView`.

So a product draws with any conforming catalogue of either kind: give
`PortrayalCatalogueManager.SetSource` an XSLT catalogue for S-131, or a Lua
catalogue for S-124, and the same processor draws it.
`PortrayalCatalogueSwapTests` checks this for every registered vector
product with a minimal catalogue of each kind.

## S-101 sequential updates

An S-101 cell can come as a base (`….000`) and ordered update files (`….001`,
`….002`, …). The updates are applied to the base before portrayal (S-100
Part 10a). `S101UpdateApplicator` in `EncDotNet.S100.Datasets.S101` applies
them; this package finds them:

- **In an exchange set**, `S101ExchangeSetUpdatePlan.Build(...)` pairs each
  base cell with its updates from the same catalogue, ordered by
  `updateNumber`. `ExchangeSetLoader` and SoundCharts use it, then call
  `DatasetPipelineFactory.CreateS101ProcessorWithUpdates(source, baseRelativePath, updateRelativePaths)`.
- **For a loose file**, `S101FilesystemUpdateDiscovery.FindSequentialUpdates(baseFilePath)`
  finds update files next to the base cell. `s100` uses it, then calls
  `DatasetPipelineFactory.CreateS101ProcessorWithUpdates(baseFilePath, updateFilePaths)`.
  `DatasetPipelineFactory.CreateProcessorWithFilesystemUpdates(baseFilePath)`
  does both steps.

Application is best-effort. A missing, out-of-order or unreadable update is
recorded in `S101DatasetProcessor.UpdateReport`, and the partly updated cell
still renders. Updates aren't applied across exchange sets or directories.

## Portrayal output without Mapsui

This package doesn't depend on Mapsui, so headless users such as the
`EncDotNet.S100` facade and `s100` don't pull it in. Processors don't build
Mapsui layers. Instead they return renderer-neutral portrayal output:

- `IVectorPortrayalSource.BuildVectorPortrayalAsync(...)` returns a
  `VectorPortrayalResult`. It holds the drawing instructions, a geometry
  provider, the resolved palette and assets, the EPSG:3857 extent, layer keys,
  the scale at which the cell goes out of its scale band, the cell's coverage
  areas (`CoverageAreas`, EPSG:4326 polygons from its `DataCoverage` surfaces,
  used to suppress overlap between cells), and the S-98 display plane
  metadata. It also carries what that render drew, for picks:
  `DrawnFeatures` (`IDrawnFeatureInfoSource`) hit-tests the features as that
  render drew them and gives their geometry and report. It finds only the
  S-412 and CAP warnings in force at the render's time, the S-124 parts it
  didn't hide, the surface analysis it drew, a tropical cyclone where it
  drew it, and live features (AIS vessels) where they were drawn at the
  map's time. `DynamicSourceProcessor.HitTestFeaturesAt` does the same for
  a time without a render, for identify. It reports each AML and S-101 feature's drawing priority and, for
  S-101, the water level adjustment applied (S-98 Appendix D-3), including
  what that water level does to each vertical clearance (the clearance on its
  datum, the water level above that datum, and the adjusted clearance or why
  it isn't adjusted). `PortrayalTimeIntervals` lists its date-dependent
  intervals. `Summary` (`PortrayalSummary`, also on `CoveragePortrayalResult`)
  gives facts for a host to describe the dataset with in its own words: counts,
  grid size, number of times, whether it's not for navigation, and
  `NothingDrawn`, why nothing is drawn. One processor can render a cell for
  several maps at different times and water levels, so a host that keeps
  per-map results picks through the result of the map it picks in. A
  processor's own `HitTestFeatures` and lookups answer for the dataset drawn
  with no time step, or at the time passed to `GetFeatureInfo` and
  `GetFeatureInfoAt`. The S-101
  processor keeps the last four adjusted display lists, so maps at different
  water levels don't re-run the depth re-portrayal on each render, and its own
  `GetFeatureInfo` reports the charted feature, with no map's adjustment.
- `IClearanceAdjustmentSource.ClearancesIn(view)`, on the S-101 processor,
  counts the vertical clearances in view that its last adjusted render
  adjusted, and those it didn't by reason (`ClearanceAdjustmentCounts`). The
  viewer's **DEPTHS** flyout shows them.
- `IVectorCellSummary.CellSummary`, on the S-57 and S-101 (and S-401)
  processors, gives a chart cell's portrayal-wide values without running the
  portrayal rules: its minimum, maximum and compilation display scales and
  its `DataCoverage` areas. The processor's own `VectorPortrayalResult` takes
  `CellMinimumDisplayScale`, `CellMaximumDisplayScale`, `CellCompilationScale`
  and `CoverageAreas` from it, so the two always agree. `s100 tiles serve`
  indexes cells with it and portrays only those a tile needs.
- `ICoveragePortrayalSource.BuildCoveragePortrayalAsync(...)` returns a
  `CoveragePortrayalResult`. It holds the `StyledCoverageLayer`s, the viewport
  and georeferencing, feature info, layer keys, and, for S-111, the arrow
  symbol scheme with its SVGs prepared.

Both methods run under the processor's render lock and copy everything they
return, so the result is safe to use from another assembly. Converting the
output to Mapsui layers, and the `MapsuiDatasetResult` type, are in
[`EncDotNet.S100.Renderers.Mapsui`](../EncDotNet.S100.Renderers.Mapsui/README.md)
(`MapsuiDatasetRenderer`), which references this package. The renderer-neutral
S-98 types (`IDisplayPlaneAuthority`, `DisplayPlaneAuthorityProvider`) stay
here; the Mapsui stack entries are in the renderer.

The ProjNet implementation of `ICrsTransformFactory` is in the separate
[`EncDotNet.S100.Crs.ProjNet`](../EncDotNet.S100.Crs.ProjNet/README.md)
package, so CRS handling doesn't need Mapsui either.

## Map presentation

`MapPresentationState` is an immutable snapshot of the display settings shared
by every dataset on a map: palette, symbol and text scale, ECDIS settings,
mariner settings, and the product-specific display modes in
`EcdisDisplaySettings.ActiveDisplayModes`. Its constructor copies the ECDIS
collections, so you can reuse one snapshot across concurrent renders.

`presentation.CreateRenderContext(processor, selectedTime)` picks the
product-specific `RenderContext` from `processor.PortrayalSpec` and applies all
the map-wide settings. S-104, S-111 and S-411 contexts carry the selected time;
other products ignore it. Use `presentation.ApplyTo(context, processor.PortrayalSpec)`
when you need your own context with a viewport, basemap or instruction filter.

`IMapPresentationController.SetPresentationAsync` applies a new
`MapPresentationState` for a host or session that owns loaded datasets. It
takes the state explicitly and applies it asynchronously, without exposing UI
refresh events or renderer types. Implementations keep ownership of the
processors, refreshes and disposal. The Mapsui backend's
`MapsuiDatasetLayerSession` uses the snapshot directly to create product
contexts, render layers, compose S-98, apply time filters and combine refreshes.

`MapDatasetId` and `MapDataset` are the matching per-dataset snapshot.
`MapDataset` combines `DatasetMetadata` (extent, CRS, display scale and time
coverage) with visibility and active flags, opacity, available and current
time, `MapDatasetSubLayer` state, the `ValidationReport` and the
`SpecVersionAssessment`. It contains no rendered layers, localized strings, UI
commands or framework events. SoundCharts projects its loaded datasets into
this model. `MapsuiDatasetLayerSession` uses it as the identity and display
state of each dataset when layers are replaced. The session also uses
`IInteroperabilityAuthorityProvider` and `MarinerSettings` to handle S-98
ordering, suppression, authority changes and the active dataset's layer band,
so SoundCharts doesn't have to.

A processor keeps no time for picks to read. Two map panes can render one
processor at two times, so a pick passes the picked map's time:
`GetCoverageInfo(latitude, longitude, time)` samples at that time, and
`GetFeatureInfo(featureRef, time)` reports an S-104 or S-111 station at the
sample nearest it. The S-104 and S-111 processors render and pick from a copy
of their coverage source at the time (`AtTime`), so a pick never waits for or
races a render at another time.

## Pick services and dataset catalog

The pick logic, which finds the vector features and samples the coverage values
at a geographic point, is shared by the MCP tools
(`EncDotNet.S100.Mcp.Tools`) and `s100 identify`, so neither depends on the
other:

| Namespace | Contents |
|---|---|
| `.Query` | `IdentifyFeaturesService`, `SampleCoverageService`, `DescribeFeatureService` and their request and result records, and the `ToolResult<T>` and `ToolError` types they return. |
| `.Catalog` | `IDatasetCatalog`, whose `ReadAreaAsync` has a host that reads datasets on demand read those in an area (`DatasetAreaRead` names those it couldn't); `CatalogAreaReader`, which makes those requests for one answer, with the stations that reach the area, and collects what wasn't read; `LoadedDataset`, `LoadedDatasetData` and `DatasetId`; `LoadedDatasetProjector`, which maps a product name to its reader, `LoadedDatasetData` variant and bounds; and `FileDatasetCatalog`, a read-only catalog backed by files, or by files in an `IAssetSource` (`FileDatasetInput.SourceFile`). |
| `.Geometry` | Point, polyline and bounding box helpers for the pick services. |
| `.Spec` | `FeatureDescriberRegistry`, which `DescribeFeatureService` uses to describe a feature per product, and the `FeatureAccessor`, `FeatureGeometryQuery` and `FeatureNames` helpers. |
| `.Time` | `FeatureValidity` and the time window query helpers. |
| `.Navigation` | `CatalogRouteCheckSources`, which builds the `RouteCheckSources` every route check in `EncDotNet.S100.Navigation` reads (S-101 charts and areas, S-102 depth with S-101 fallback, S-104 water level with harmonic tide predictions after it when `RouteCheckSourceOptions.TidePredictions` is set, the charts' water mask, S-122 protected areas, S-124 warnings, and wind and waves from GRIB2 and NetCDF weather grids) from a catalog snapshot, and `RouteCheckSourceCache`, which keeps one per snapshot and lets a host switch tide predictions on and off; `RouteReadArea`, the boxes along a route to pass to `IDatasetCatalog.ReadAreaAsync` before a check; `FleetPassages`, which turns a fleet vessel and its route's `PassagePlan` into a `VoyageAssignment` and into the passage that remains; `TidePredictionWaterLevelSource`, the predicted water level of an `EncDotNet.S100.Tides.Stations` catalogue, nearest station by water; and `PassagePlaceNames`, which labels a point on a passage from named S-101 water and land areas ("Thorn Channel · off Calshot"). |
| `.Watch` | `ChartWatchFeatureSource`, which finds the charted features a shore watch uses in a catalog snapshot, as `ChartWatchFeature`s: VTS areas, S-127 ship reporting services, calling-in points (with orientation, traffic flow, channels, call sign and the vessel and cargo categories that must report, and the `ReportingLine`s they make), anchorages, fairways, TSS parts and berths, which `GetAnchorGrounds` gathers for an `AnchorWatch`; and `ChartReportingRules`, which maps those categories to AIS ship types. See [Shore watch features](#shore-watch-features). |

SoundCharts' `ViewerDatasetCatalog` and the headless `FileDatasetCatalog` both
use `LoadedDatasetProjector`, so a pick from `s100` produces the same catalog
entries as one in SoundCharts. The exception is S-57: SoundCharts projects S-57
cells from their loaded `S57DatasetProcessor`, so its entries include any
exchange-set updates the processor applied. The MCP `identify_features`,
`sample` and `describe_feature` tools map `ToolResult<T>` onto the MCP
protocol.

### Shore watch features

`ChartWatchFeatureSource.FromDatasets` reads the features a shore watch
(`EncDotNet.S100.Tracking.Watch`) uses from loaded datasets into
`ChartWatchFeature`, which keeps the feature's dataset and feature ids, its
geometry and the attributes a watch reads:

| Kind | S-101 FC 2.0.0 / 2.1.0 (and S-57 through it) | S-127 FC 2.0.0 |
|---|---|---|
| `VesselTrafficServiceArea` | `VesselTrafficServiceArea` | `VesselTrafficServiceArea`, with the ids its `consistsOf` role names |
| `ShipReportingService` | — | `ShipReportingService`, with its `consistsOf` ids |
| `RadioCallingInPoint` | `RadioCallingInPoint` (`RDOCAL`), point or curve | `RadioCallingInPoint`, point or curve, with `callSign`, `categoryOfVessel` and `categoryOfCargo` |
| `AnchorageArea` | `AnchorageArea` (`ACHARE`), point or surface | — |
| `Fairway` | `Fairway` (`FAIRWY`) | — |
| `TrafficSeparationSchemePart` | `TrafficSeparationSchemeLanePart`, `SeparationZoneOrLine` surfaces, `TrafficSeparationSchemeCrossing`, `TrafficSeparationSchemeRoundabout` | — |
| `Berth` | `Berth` (`BERTHS`), `MooringArea` | — |

Calling-in points carry every `orientationValue`, their `trafficFlow` (as
`TrafficFlow`) and their `communicationChannel`s. `ToWatchArea()` makes a
`WatchArea` from a feature with a surface, named after it and linked back to
it; `In(area)` lists the features that reach into a watch area, such as the
calling-in points its reporting lines come from. `SuggestLimits(area)` gives
the encounter limits a new area should start at: **Harbour** when it overlaps
an anchorage or fairway, otherwise **Standard**. `GetAnchorGrounds(areas)` gives
the anchorages, fairways, TSS parts and berths that reach into the watch areas,
for an `AnchorWatch`.

`AddReportingLines(area)` returns the area with the lines of the calling-in
points in it, and of those its S-127 service area consists of. It leaves out
the points the area already has a line for, and a point charted twice (within
50 m, with the same traffic flow and orientations).

`ToReportingLines()` makes a calling-in point's `ReportingLine`s: a solid
line per curve, and per point a line across its first `orientationValue`,
half a nautical mile each side, flagged `IsFromPoint`. Each line takes the
feature's orientations, traffic flow, channels, call sign and link, and a
`ReportingRule` from `ChartReportingRules.FromCategories`, which maps
`categoryOfVessel` (S-127 FC 2.0.0) and `categoryOfCargo` (S-127 FC 2.0.0,
S-101 FC 2.0.0/2.1.0) to AIS ship types (ITU-R M.1371-5 Table 53):

| Category | AIS ship types |
|---|---|
| Vessel 1, 2, 4, 7, 16 (general cargo, container, bulk, refrigerated, livestock) | 70–79 cargo |
| Vessel 3 (tanker) | 80–89 tanker |
| Vessel 5 (passenger) | 60–69 passenger |
| Vessel 6 (roll-on roll-off) | 60–79 passenger and cargo |
| Vessel 8 (fishing) | 30 |
| Vessel 9 (service) | 31–33 towing, dredging; 52 tug; 53 port tender |
| Vessel 10 (warship) | 35 military operations |
| Vessel 11, 12 (towed or pushed unit, tug and tow) | 31–32 towing; 52 tug for tug and tow |
| Vessel 13 (light recreational), 17 (sport fishing) | 36–37 sailing and pleasure; 37 |
| Cargo 1 (bulk) | 70–89 cargo and tanker |
| Cargo 2, 3, 6, 8, 10, 12–15 | 70–79 cargo |
| Cargo 4, 11 (liquid, liquid bulk) | 80–89 tanker |
| Cargo 5 (passenger) | 60–69 passenger |
| Cargo 7 (dangerous or hazardous) | second digit 1–4 (IMO category X, Y, Z, OS) of 2x, 4x, 6x, 7x, 8x, 9x |
| Vessel 14, 15 (offshore installations), cargo 9 (ballast) | none |

The rule takes the union of both lists. With no category, or none that maps,
it is `ReportingRule.All`.

```csharp
using EncDotNet.S100.Datasets.Pipelines.Watch;

var features = ChartWatchFeatureSource.FromDatasets(catalog.Datasets);
var vts = features.Find(datasetId, featureId)?.ToWatchArea();
if (vts is not null)
{
    var callingInPoints = features.In(vts, ChartWatchFeatureKind.RadioCallingInPoint);
}
```

### Coverage sampling

`SampleCoverageService` (the MCP `sample` tool, and `s100 identify`)
doesn't know any product. It samples the catalog entries of the requested spec
whose payload implements `ICoverageSampler`, a processor capability in
`EncDotNet.S100.Core`:

- `ICoverageSampler.FindSites(query)` says where the dataset can answer a
  point: the grid node nearest it, or every station of a station series. Each
  `CoverageSampleSite` has a kind (grid or station), a rank (cell area or
  distance), the run, its time steps' window, and `Read` / `ReadSteps`, which
  return a `SampledValue`.
- `CoverageSampling` chooses between datasets and sites and applies the time
  handling: grids before stations, the run covering the requested time, the
  finest grid or nearest station, then the newest run; one step of tolerance
  at either end; `time_out_of_range` or the nearest step; and range and
  series windows with `truncated`, `coveredFrom` and `coveredTo`. The
  `SampleAt`, `SampleWindow` and `SampleAlong` extension methods do the same
  for one sampler, without a catalog.
- `SampledValue.GetFields()` describes any sample as `SampledField`s, each with
  a `Name`, `Quantity` (`depth`, `water_level_height`, `current_speed`,
  `significant_wave_height`), `Unit` (`m`, `kn`, `deg`) and `Value`. S-102,
  S-104 and S-111 keep their typed shapes (`DepthSample`, `WaterLevelSample`
  and so on), so their MCP output is unchanged. A new product returns a
  `CoverageFieldsSample` (MCP `$kind` `"fields"`), whose fields reach MCP
  callers with no tool changes.

`S102DatasetProcessor`, `S104DatasetProcessor` and `S111DatasetProcessor`
implement the capability, and so do their catalog payloads (`S102CoverageData`,
`S104CoverageData`, `S104StationSeriesData`, `S111CoverageData` and
`S111StationSeriesData`), with the same code. A product with no payload of
its own reaches the catalog as a `ProductDatasetData` that also implements
`ICoverageSampler`. A spec
with no sampler loaded is `spec_not_supported_for_tool`, except S-102, S-104
and S-111, which report no coverage.

## Validation

Every processor implements `IDatasetProcessor.Validate()`:

```csharp
ValidationReport? Validate();
```

It works the same way for every product:

- **Runs once.** The first call runs the product's rule pack (from its
  `EncDotNet.S100.Datasets.Sxxx.Validation` namespace) on the parsed dataset
  and caches the `ValidationReport`. Later calls return the cached report.
  Validation doesn't depend on palette, opacity or time step, so the cache is
  valid for the processor's lifetime.
- **Depends only on the parsed dataset.** Each finding has a rule ID, a
  severity, a message, an optional `GeoPosition` or `BoundingBox`, and a
  `RelatedFeatureId`: the feature identifier for vector features, or the HDF5
  group path for coverages.
- **`null` means there's no rule pack; `ValidationReport.Empty` means the rules
  ran and found nothing.** Every product in the table above has a rule pack,
  but an S-401 dataset returns `null`, and so does a processor that doesn't
  override `Validate()`. A UI can use the difference to show "not validated"
  rather than "no findings".
- **Schema failures become findings.** Coverage processors catch
  `S100DatasetSchemaException` and return a single `Sxxx-PROJ-SCHEMA` finding
  with the `GroupPath`, attribute name and specification reference. Vector
  processors reserve `Sxxx-PROJ-PARSE` for the same purpose.

For the rules each pack checks, see the product package READMEs, for example
[`EncDotNet.S100.Datasets.S101`](../EncDotNet.S100.Datasets.S101/README.md#validation).
To write your own rules, see
[Custom catalogues and validation](../../docs/catalogues-and-validation.md).

### Validate datasets together

`S158Part98Rules` (namespace `.Validation`) checks datasets that are used
together, from IHO S-158:98 Ed 1.0.0. Its model is an
`InteroperabilityDatasetSet`: the `LoadedDataset` of each file, with its
exchange catalogue entry when there is one. `InteroperabilityDatasetSet.ReadAsync`
reads it from an exchange set. To compare loose files:

```csharp
var catalog = FileDatasetCatalog.Build(
    [
        new FileDatasetInput(new DatasetId("enc"), "S-101", "101AA00TEST.000"),
        new FileDatasetInput(new DatasetId("depths"), "S-102", "102AA00TEST.h5"),
    ],
    new ProjNetCrsTransformFactory());
var set = new InteroperabilityDatasetSet
{
    Datasets = [.. catalog.Datasets.Select(d => new InteroperabilityDataset { Dataset = d })],
};
var report = S158Part98Rules.Default.Run(
    set,
    new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() });
```

| Check | Class | Reports |
|---|---|---|
| `98_1001` | Warning | Overlapping datasets whose horizontal CRSs are on different datums |
| `98_2001` | Warning | S-104 data whose `dataDynamicity` doesn't suit water level adjustment |
| `98_3001` | Critical | S-102, S-104 or S-111 grids for the same scales that overlap by more than a cell |
| `98_3003` | Critical | S-101 cells for the same scales that overlap by more than 5 m |
| `98_3004` | Error | Areas of one S-102 or S-104 dataset on different vertical datums that overlap by more than a cell |
| `98_4001` | Warning | S-104 or S-111 grids that cross the 180° meridian or go past a pole |
| `98_7001`, `98_7002` | Critical | An S-102 or S-104 vertical datum that isn't the ENC's sounding datum: of the whole dataset, or of each feature instance |
| `98_7003` | Warning | S-102 depths inside land or unsurveyed areas of the largest-scale ENC |
| `98_7004` | Warning | S-102 depths shoaler than the ENC's depth areas, soundings or `valueOfSounding` |
| `98_7005` | Warning | S-111 speeds above the ENC's tidal stream `speedMaximum` |
| `98_7007` | Error | S-102 or S-104 cells without a value that aren't over the ENC's land or unsurveyed areas |

- **Findings.** `DatasetId` is the dataset to look at first and
  `RelatedDatasets` names the other. Two datasets get one finding for each
  check, with the number of cells and the `BoundingBox` around them.
- **Not checked.** `ValidationReport.NotChecked` lists the comparisons the data
  don't allow, such as with an ENC that has no `SoundingDatum`, and the datasets
  in `InteroperabilityDatasetSet.Unread`: those of an exchange set that are
  encrypted, compressed or can't be read.
- **Scales.** S-102 files don't give display scales, so `98_3001` needs
  `InteroperabilityDataset.Metadata` for them.
- **Memory.** The set keeps the grids' values, so drop it after the run.
- S-57 cells and data that isn't S-100 aren't compared.
- **Repeats.** When you also run the datasets' own rule packs, pass both reports
  to `S158Part98Rules.WithoutRepeats`. It drops the `98_4001` findings that
  `S158Part100Hdf5Rules` already has.
- **Other checks.** The S-158:98 checks of the exchange catalogue are in
  [`S158Part98ExchangeSetRules`](../EncDotNet.S100.ExchangeSets/README.md#check-the-catalogue-against-s-15898).
  `CheckCoverage` counts both packs, and `NotImplemented` gives the reason for
  `98_7006`, which neither has.

See [S-158:98 interoperability checks](../../docs/design/s158-98-interoperability-checks.md)
for how overlap is decided.

### Validate S-101 cells with their files

`S101DatasetProcessor.Validate(ValidationContext?)` runs the S-101 pack with a
context. Pass an `S101DatasetFiles` (the base cell's and update files' bytes)
as its `Services` and the S-158:101 update, encoding and file-size checks run
as well; the processor doesn't keep the bytes itself, and only the
context-free report is cached. `s100 validate` does this for an S-101 cell and
its updates.

`S101ExchangeSetValidation` does it for the S-101 cells of an S-100 exchange
set: `ReadAsync` groups the catalogue's S-101 datasets into base cells and
updates, with each file's catalogue bounding box, bounding polygons and
`updateNumber` and the set's support files, and `Validate` runs the pack on
each cell with its updates applied. `Validate` takes a
`FeatureCatalogueManager` and checks each cell against its own edition's
feature catalogue. See
[the S-101 README](../EncDotNet.S100.Datasets.S101/README.md#update-exchange-set-and-encoding-checks).

### Read dataset facts for the exchange-set checks

`ExchangeSetDatasetFactsReader.ReadAsync` reads what each dataset of an S-100
exchange set says about itself (product, edition, issue date, limits, temporal
extent, grid spacing and the files it refers to) from its ISO 8211 `DSID`
field, its GML `DatasetIdentificationInformation` or its HDF5 attributes. Pass
the result to `ExchangeSetValidationOptions.DatasetFacts` so the S-158:100
checks can compare the catalogue with the datasets. It leaves out encrypted,
compressed, cancelled and missing datasets, and any it can't read. See
[the ExchangeSets README](../EncDotNet.S100.ExchangeSets/README.md#check-an-exchange-set-against-s-158100).

### Validate S-57 cells

`S57DatasetProcessor.Validate()` runs `S58Rules.Default`, the IHO S-58 Ed
8.0.0 checks (rule IDs `S58-<check>`), on the raw `EncDotNet.S57.S57Document`
after its updates are applied, for maritime and inland cells alike. The S-101
or S-401 translation isn't checked; translation problems are in the
translation diagnostics. See
[the S-57 README](../EncDotNet.S100.Datasets.S57/README.md#s-58-checks).

### ValidationRunner

`ValidationRunner` is the product-neutral entry point SoundCharts and the MCP
server use. Given an `IDatasetProcessor`, it calls `Validate()` and converts
the result into the host's shape, such as UI rows or an MCP tool response,
without the host knowing each product's rule namespace.

## S-98 interoperability

The S-98 engine is in the `EncDotNet.S100.Datasets.Pipelines.Interoperability`
namespace: `InteroperabilityAuthority`, `LayerStackBuilder`, `S98RuleContext`,
`S98DefaultRules`, `S98SuppressionPolicy`, and the load-order fallback
`LoadOrderInteroperabilityAuthority`. It works on renderer-neutral
`SubLayerStackItem` and `StackPayload` values.

Sub-layers carry their own plane. The default plane for a product, for a
caller with no sub-layer in hand, is the registration's `DefaultPlanes` trait:
pass `ProductRegistry.DisplayPlanes` to `new InteroperabilityAuthority(...)`.
A parameterless `InteroperabilityAuthority` knows no products and answers
`OtherChartOverlays` for every product.

The authority gives each sub-layer a display plane (Under Radar, Standard, Over
Radar or Dynamic Arrows) and a priority within that plane. It then applies the
inter-product rules (R-101-102, R-101-124, R-104, R-111), which drop or change
sub-layers that other loaded products supersede. Suppression filters
`DrawingInstruction`s, matched by their `VectorFeatureTag`, rather than Mapsui
features, so the same decision drives both renderers:

- **SoundCharts**: `DatasetLoaderService` orders and suppresses
  `SubLayerStackItem`s, then maps the result back to the Mapsui layers it has
  built.
- **`ChartCompositor`** (in `EncDotNet.S100.Rendering.Engine`): runs the same
  engine and turns each ordered vector or coverage sub-layer into a Skia
  `CompositeLayer`. It paints all datasets in
  one shared viewport without Mapsui, with the same order and depth suppression
  as SoundCharts, such as drawing S-101 under S-102 (S-98 Annex A §A-6.9.1).
  The public entry point is the `EncDotNet.S100` facade's
  `IReadOnlyList<S100Layer>` render overload.

For the design, see [S-98 interoperability](../../docs/design/s98-interoperability.md).

## Other utilities

- `MapPresentationState`, `IMapPresentationController`, `MapDataset`,
  `MapDatasetId`, `MapDatasetSubLayer`, `EcdisDisplaySettings`,
  `FeatureInfoBuilder`, `PickAttribute`, `CoveragePickHelper` and
  `StationTimeSeriesSnapshot`: shared building blocks for the processors'
  render, feature info and coverage info methods.
- The names and values that the processors word themselves are in
  `PickText.resx`, and reach a pick row as `PickAttribute.NameText` and
  `ValueText`. `Name` and `DisplayValue` are always English; see
  [Texts in other languages](../EncDotNet.S100.Core/README.md#texts-in-other-languages).
- `FeatureInfoBuilder.Build(attributes, decoder)`: the pick rows of a GML
  feature from its `S100AttributeSet` (S-100 Part 3 §3-5.3), in encoded order:
  one row per value of a repeated attribute and nested rows for complex
  attributes at any depth. An enumeration shows the catalogue's label for its
  code, or the dataset's own label when the catalogue has none.
- `IceEggCode` and `IceEggCodeBuilder`: the WMO / SIGRID-3 "egg code" of an
  S-411 sea-ice or lake-ice feature, ready to draw (S-411 Ed 1.2.1 Annex A).
  `IceEggCodeBuilder.Build` assembles the total concentration (`iceact`), up to
  three ice types inside the oval (partial concentration `iceapc`, stage of
  development `icesod`, form of ice `iceflz`), the thinner fourth and fifth
  ice classes outside the oval (Cd/Ce, Sd/Se, Fd/Fe), and snow depth as a
  caption.
- `FeatureInfo.Edition` (`FeatureEditionInfo`): for a product bundled at
  more than one catalogue edition (S-101), the edition that drew a picked
  feature, the edition its chart was made for when they differ, and, when
  conversion gave it another type, the type the chart encodes with its name in
  that edition. `S101DatasetProcessor` sets it, names the feature by the type
  it's drawn as, and keeps an attribute value that only the chart's edition
  defines as a row marked `PickAttribute.IsNotInEdition`, named by that
  edition's catalogue (`FeatureInfoBuilder.BuildTree`'s `chartDecoder`).
- `PickSection`, `IPickContributor` and `PickContributorRegistry`: pick
  report content that isn't attribute rows, such as the ice egg code.
  `FeatureInfo.Sections` holds a feature's sections, at most one per kind.
  A host runs `PickContributorRegistry.Default.Apply` on a processor's
  `FeatureInfo`, which adds the sections each registered contributor
  produces; SoundCharts' pick report, the map session's `PickAsync` and
  `S100FeatureCatalogue.GetFeature` all do, and MCP's `identify_features` and
  `describe_feature` run the same contributors. `IceEggCodeContributor` adds
  an `IceEggCodeSection` to an S-411 sea-ice or lake-ice feature, or to any
  feature from another product or source that carries a total or partial
  concentration under the S-411 codes. Each value carries its feature
  catalogue definition when the processor implements
  `IListedValueDefinitions` (the GML processors do), so a pick report can
  show the meaning on hover. A processor can also add sections itself:
  `S104DatasetProcessor` and `S111DatasetProcessor` give a station feature a
  `StationSeriesSection` with its whole time series, which hosts chart from
  its channels, and `S124DatasetProcessor` gives a warning part a
  `NavigationalWarningSection`. `S123DatasetProcessor` gives an S-123 radio
  station or service area a `RadioServiceSection`: a `RadioServiceInfo` with
  its frequencies and channels, schedules and contacts, gathered from the
  information types it references. A `VectorDatasetProcessor` subclass adds
  sections by overriding `BuildPickSections`. `FeatureInfo.EggCode`,
  `FeatureInfo.StationSeries` and `FeatureInfo.NavigationalWarning` still
  read their sections, but are obsolete. `PickSectionKindRegistry` registers each kind with a
  description and source-generated JSON metadata, which MCP serializes it
  with; a section of an unregistered kind reaches MCP as its rows.
- `ExternalTextFileResolver`: reads the text of external files named by S-100
  `fileReference` attributes (S-101 feature catalogue; S-57 `TXTDSC` and
  `NTXTDS`, for example on Caution Area and Tidal Stream Panel Data) from the
  dataset's exchange-set asset source. When the exchange-set catalogue's
  `supportFileDiscoveryMetadata` is available (`ExchangeSetLoader` builds it
  and passes it through the factory), the file is found through it first, as
  an ECDIS does, which honours the `support/` folder the catalogue declares.
  Otherwise it looks in the dataset folder, the exchange-set root, and a
  sibling `support/` folder. `S101DatasetProcessor` uses it, through
  `FeatureInfoBuilder.ResolveFileReferences`, to fill
  `PickAttribute.ExternalText`, so a pick report can show the referenced text.
  `FeatureInfoBuilder.CollectResolvedFileReferences` and
  `WithoutResolvedFileReferences` move those texts out of the attribute table
  into their own section.
- `VectorDatasetProcessor<TFeature>`: the base class for the GML processors
  (S-122, S-123, S-124, S-125, S-127, S-128, S-129, S-131, S-201, S-411, S-412,
  S-421). See [Portrayal engine and profiles](#portrayal-engine-and-profiles).
  `S124DatasetProcessor` adds a `NavigationalWarningSection` to a
  `NavwarnPart`: a `NavigationalWarningInfo` with the series and number, type,
  validity, area, issuer and the message text in each language, read through
  the warning's preamble. `NavigationalWarningInfo.StatusAt` tells whether the
  warning is in force at a time, judged on that warning alone.
  `GetNavigationalWarnings` lists every part with its feature id and ordinal
  without picking, including parts with no geometry, which a pick can never
  reach. `GetNavigationalWarningMessage` returns the dataset's warning as a
  whole, which a cancellation or an in-force bulletin with no parts still
  has. The info also carries the warning's `Reference` (series, number, year,
  interoperability identifier), the warnings it `Cancels`, what it lists
  when it's an in-force bulletin (`InForceBulletin`), and its
  `AffectedAreas`, which the route check uses.
- `NavigationalWarningSet` (in Core) judges every loaded warning together
  (S-124 Edition 2.0.0 §9.2.1). `StatusAt(warning, time)` returns the status
  and why: the warning's cancellation date, a warning that cancels it, or the
  latest in-force bulletin for its series leaving it out, then its validity
  ranges. A warning left out of a bulletin is reported as cancelled, as S-98
  §12.12 has ECDIS do. A bulletin judges only warnings published before it,
  and a later bulletin replaces an earlier one. Warnings and bulletins
  without a publication time (all of Edition 1.0.0) are never judged by
  bulletins. `IsInForceAt` is the test a renderer needs, and
  `LatestBulletins` lists each series' latest bulletin with the warnings it
  lists that aren't loaded (§9.2.2). A bulletin is recognised by a
  `References` with `referenceCategory` 3 (In-Force).
- `Navigation/RouteWarningSources`: the S-124 warning parts of loaded datasets
  as `RouteWarning`s for the route check's `WarningCheck`, and `SetFromDatasets`, the
  `NavigationalWarningSet` to judge them with (see the Navigation package's
  README).
- `AssetSourceHelpers`: set-up helpers for exchange sets and loose datasets.
- `Diagnostics/`: the `ActivitySource` and `Meter` instrumentation that the
  OpenTelemetry exporter uses. See [Observability](../../docs/observability.md).

## Chart reference index

`ChartReferenceIndex` (namespace `EncDotNet.S100.Datasets.Pipelines.Reference`)
is a searchable reference of one product's catalogues, the S-100 counterpart
of INT 1 / Chart No. 1. It is built from the feature and portrayal catalogues
you pass, so a catalogue the user adds or replaces is described as it draws:

```csharp
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Reference;
using EncDotNet.S100.Features;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;

using var fcStream = Specification.TryOpenFeatureCatalogue("S-101");
var features = fcStream is null ? null : FeatureCatalogueReader.Read(fcStream);
using var portrayal = await PortrayalCatalogueProvider.OpenAsync(
    Specification.CreatePortrayalCatalogueSource("S-101"));

var index = await ChartReferenceIndex.BuildAsync(new SpecRef("S-101", default), features, portrayal);

foreach (var hit in index.Search("BCNLAT"))
    Console.WriteLine($"{hit.Match}: {hit.Entry.Name}");
```

It has four kinds of entry, each addressed by a `ReferenceKey` (spec, kind
and code):

- `FeatureTypeEntry`: the feature type's name, S-57 acronym and definition,
  and what its portrayal rule draws. `Uses` lists each symbol, line style,
  area fill or symbol family with the conditions that choose it; `ColorFills`
  and `Pens` the plain fills and lines. `ViewingGroups` lists every viewing
  group the rule sets, by geometry or case, and `PrimaryViewingGroup` the most
  visible one, which gives the display category and the Chart 1 section.
- `PortrayalItemEntry`: a symbol, line style or area fill with its
  description, its SVG `iho:source` and the feature types that use it. A
  family a rule assembles from numbers (`SOUNDG`, `SOUNDS`, `SAFCON`) is one
  entry whose `Members` are the individual symbols. A symbol's `UsedIn` lists
  the line styles and area fills that place it (along a line, or as a fill
  pattern), and a line style's or fill's `Places` lists those symbols.
  `IsUnreached` marks items that are never drawn: no rule names them, and no
  line style or fill a rule names places them.
- `AttributeEntry`: a simple attribute with its listed values and the feature
  types whose rules test it.
- `DisplaySettingEntry`: a portrayal context parameter, such as Simplified
  symbols, and the feature types whose rules branch on it.

Viewing group names and display categories come from the catalogue document
you pass as `document`, or from the provider's upstream one when you pass
none. Pass the effective catalogue's document so that groups a portrayal
workaround's overlay adds are named and placed in the display modes the
renderer shows them in (for S-123, `s123.viewing-group-layer` puts 31020 and
the other rule groups in all three modes):

```csharp
using var portrayals = new PortrayalCatalogueManager(ProductRegistry.Default.ResolveEffectiveCatalogueAsync);
portrayals.SetSource("S-123", Specification.CreatePortrayalCatalogueSource("S-123"));
var spec = new SpecRef("S-123", default);
var effective = await portrayals.GetEffectiveCatalogueAsync(spec);
var s123 = await ChartReferenceIndex.BuildAsync(spec, null, portrayals.GetProvider(spec), effective.Document);
```

The rules are read statically, without running them. Lua rules (S-101, S-123, S-131,
S-401) give each item the conditions of its enclosing `if`/`elseif`/`else`
blocks, and `require`d shared rules are followed, so Depth Area's DEPVS fill
is marked as reached through DEPARE03 and SEABED01. XSLT rules give each
template's feature type and match predicate, with `xsl:if`/`xsl:choose` tests,
named-template calls and `xsl:include`s followed. Each condition is a
`RuleCondition`: an attribute code, index, operator and value code, a context
parameter and its state, the primitive, the feature type, or, for what the
reader can't break down (computed values, `or`), the source text. Each
condition carries its line number. A viewer puts conditions into words with the
feature catalogue's labels. Static reading can't evaluate computed values,
and an `else` after several cases reads as `Otherwise`.

`Search` ranks an exact code or S-57 acronym first, then a name or code
prefix, then other text: definitions, symbol descriptions and the labels of
the values the rule conditions test. Building the S-101 index takes about
100 ms. The design is in `docs/design/symbol-dictionary.md`.

S-57 cells are drawn with the S-101 catalogue. `FindFeatureTypeByS57Alias`,
`FindAttributeByS57Alias` and `S57Aliases`, built with the index, map a code
left as an S-57 acronym to its S-101 entry through the feature catalogue's
aliases. An acronym that no entry has, or that more than one entry shares,
maps to nothing. S-101 splits `LIGHTS` into three feature types, for
example:

```csharp
index.FindFeatureTypeByS57Alias("BCNLAT");        // Lateral Beacon
index.FindAttributeByS57Alias("COLOUR");          // Colour
index.S57Aliases.ListedValues("COLOUR", "3,1");   // Colour, with Red and White
```

`AttributeEntry.ListedValuesOf` reads a value such as `3,1` as listed
values.

### Which case a feature took

`IRuleTraceSource`, on `S101DatasetProcessor` and `S57DatasetProcessor`,
portrays one feature again in its own Lua state with a line hook and returns
its drawing instructions and the rule lines that ran (`LuaFeatureTrace`). A
symbol use whose `RuleUse.Line` is among them was drawn by that case, and
every condition on the way to it held:

```csharp
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Scripting.LuaCSharp;

if (processor is IRuleTraceSource traceable
    && await traceable.TraceFeatureAsync(featureId, new LuaCSharpLuaEngine(), MarinerSettings.Default) is { } trace)
{
    // featureType: the feature's FeatureTypeEntry in the ChartReferenceIndex.
    var ran = trace.Lines.ToHashSet();
    var taken = featureType.Uses.Where(u => ran.Contains(new(u.RuleFile, u.Line)));
}
```

The trace runs on the engine you pass, which needs a line hook (LuaCSharp),
whichever engine draws the map, and never touches the render path's state or
caches. The feature is portrayed once before the traced run, so the trace has
no rule file's load-time lines in it. An `else` branch's conditions carry the
`else` line, where Lua runs nothing, so that line never appears: the use's own
line shows the branch was taken.

### Probe results

Static reading can't say which symbol a given set of values draws when the
rule works values out. `RuleProber` runs the rules instead: each feature
type's rule over synthetic features with the values its conditions test, in
a LuaCSharp trace session (`LuaRuleExecutor.OpenTraceSessionAsync`),
whichever engine draws the map. The result is a `RuleProbeSet`: for each
feature type, the inputs varied (`ProbeInput`: the primitive, attributes and
display settings, with their values), and for every combination of them a
`ProbeOutcome` with the drawn parts (`symbol:BCNLAT21`, `line:…`, `colour:…`)
and the conditions that held, named by rule file and line as `RuleCondition`s
are. A feature type with more than 512 combinations is cut down and marked
`IsPartial`. Only S-101 is probed for now.

```csharp
var probes = await RuleProbeStore.LoadOrProbeAsync(
    "S-101", featureCatalogueHash, portrayalCatalogueHash, cacheDirectory,
    ct => RuleProber.ProbeAsync(index, features, portrayal, LuaEngineFactory.CreateForTracing(),
        featureCatalogueHash, portrayalCatalogueHash, cancellationToken: ct));
index = index.WithProbes(probes);

var beacon = index.Probes!.Find("LateralBeacon")!;
foreach (var variant in beacon.GetVariants())
    Console.WriteLine(string.Join(", ", variant.Outcome.Parts));
```

The results for the bundled S-101 catalogues are committed next to them, in
`content/S101/<version>/pc/rule-probes.json`, keyed by the two catalogue hashes, and
`RuleProbeStore.LoadOrProbeAsync` reads them when the hashes match. Otherwise
it reads the disk cache, or probes and caches the results. Probing S-101 takes
about 5 to 6 seconds on 4 cores.

Numeric display settings are held at the values in
`RuleProber.DistinctSettingValues` (S-101: safety contour 30 m, safety depth
40 m, deep contour 50 m; they all default to 30 m), or
`RuleProberOptions.SettingValues`, and the set records them in
`RuleProbeSet.SettingValues`. The values are kept apart so that a pair of
combinations either side of one of them belongs to that setting alone:
`ChartReferenceIndex.SettingStraddles(probe, "SafetyDepth")` returns the
numeric attributes probed either side of the safety depth.

```csharp
var wreck = index.Probes!.Find("Wreck")!;
foreach (var s in index.SettingStraddles(wreck, "SafetyDepth"))
    Console.WriteLine($"{wreck.Inputs[s.Input].Code}: {s.Low} → {s.High}"); // valueOfSounding: 39.9 → 40.1
``` `s100 reference probe` writes the committed file;
see the [CLI README](https://github.com/philliphoff/EncDotNet.S100/blob/main/tools/EncDotNet.S100.Cli/README.md#reference-probe).

### Conditions in words and glyphs

`RuleConditionText` puts a use's conditions into words with the feature
catalogue's names, such as "Simplified symbols is on · Colour is red · Beacon
shape is a stake, pole, perch or post". It returns `TermText`, whose runs
name the attribute, listed value or display setting entry each word stands
for, so a host can make them links. `LeadGlyph.For` picks the glyph a feature
type or item leads with, and `ChartReferenceArtwork` reads the catalogue
artwork and builds its legend row for `LegendGlyphRenderer`. SoundCharts'
Reference tab and `s100 reference export` both use them, so they say and
draw the same things.

The words are English. For another language, pass a `RuleConditionWording`:

```csharp
var german = new RuleConditionWording(CultureInfo.GetCultureInfo("de"));
var words = RuleConditionText.Describe(use.Conditions, index, wording: german);
```

The catalogue's own names, such as "Colour" and "red", stay as they are. Words
without a translation are in English.

`LeadGlyph.For` prefers, in turn: the feature type's own point symbol (never
the default `?`), its colour fills as an area patch, its area fill, then its
line. A line feature type (only the `curve` primitive) tries its line first,
solid before dashed, so Depth Contour leads with its `DEPCN` line rather than
the safety contour label. A symbol family a rule assembles from digits, such
as `SOUNDG`, leads only when nothing else does, and `IsFamilyMember` marks
it. When the rules draw no symbol, line or fill, the kind is `TextOnly` if
they draw text (`FeatureTypeEntry.DrawsText`, as for Deep Water Route's name)
and `NotDrawn` otherwise (Data Coverage); `ShowsLabel` tells a host to show
a label instead of artwork.

`ChartReferenceArtwork.BuildAsync` draws both kinds of area as the same
inset patch: a rounded square edged in the palette's `CHGRD`. A colour fill
is a `SymbolLegendEntry` of that square; an area fill is a `FillLegendEntry`
with its `Edge` set, so `LegendGlyphRenderer` clips the pattern inside the
square instead of filling the whole tile, as Seabed Area's `RCKLDG01` shows.

A probe outcome records a plain line as `pen:DEPCN,0.32,solid`;
`PenUse.FromPart` reads it back (and an older `line:_simple_` as a grey
line), so a host can draw a variant cell's line as a `LeadGlyphKind.Pen`.

```csharp
var beacon = (FeatureTypeEntry)index.FeatureTypes.First(f => f.Code == "LateralBeacon");
foreach (var use in beacon.Uses)
    Console.WriteLine($"{use.ItemId}: {RuleConditionText.Describe(use.Conditions, index)}");

var artwork = new ChartReferenceArtwork(portrayal);
var row = await artwork.BuildAsync(LeadGlyph.For(beacon, index, simplifiedSymbols: true), PaletteType.Day);
using var bitmap = LegendGlyphRenderer.RenderFitted(row!, 48, 48, deviceScale: 2f, padding: 6.7f);
```

## S-101 render caching

This section describes internals, for contributors.

`S101DatasetProcessor` caches the Lua drawing instructions between renders.
They depend only on the `MarinerSettings` and the ECDIS display state (display
category and hidden S-101 viewing groups and display planes). They don't depend
on the palette or the symbol and text scale, which the renderer applies later.
So a Day, Dusk or Night palette switch, the most common re-render, reuses the
cached instructions and skips the Lua portrayal, which can take several
seconds. The internal `BuildPortrayalCacheKey` builds the key, and the internal
`PortrayalCacheHits` and `PortrayalCacheMisses` counters (visible to tests
through `InternalsVisibleTo`) let tests check it.

The key has to summarise everything that feeds the portrayal, so
`EcdisDisplayExtensions.ApplyTo` clears earlier viewing-group overrides before
it applies the current hidden set. The catalogue's visibility then depends only
on the settings, not on the order of earlier calls. `BuildVectorPortrayalAsync`
is serialized by a `SemaphoreSlim`: the processor keeps one catalogue whose
palette, viewing-group and display-plane state changes on each build, and
SoundCharts can start a new render while one is running.

That cache only helps an open processor. A shared cache
(`IPortrayalInstructionCache`, in `EncDotNet.S100.Core`'s
`Pipelines.Vector.Caching`) lets a new processor for a cell portrayed before
skip the Lua run, including after a restart when the host passes a
`DiskPortrayalInstructionCache`. On a miss in the processor's own cache, the
pipeline runs inside `GetOrCompute(key, factory)` with the key
`"{portrayalContentHash}|{BuildPortrayalCacheKey(...)}"`.

`GetPortrayalContentHashAsync()` (calculated once) is a SHA-256 over:

- the dataset content;
- the resolved feature and portrayal catalogue content, from
  `ICatalogueProvider<T>.GetCatalogueHashAsync`: the SHA-256 of the feature
  catalogue XML, and a SHA-256 over the portrayal catalogue XML and the bytes
  of every asset it declares, including each rule file's Lua source, symbols
  and palettes;
- the module version IDs of the pipeline, executor, Lua engine, portrayal and
  feature assemblies.

Any change to the dataset, a catalogue override, the bundled rules or the
engine therefore misses and recomputes. The hash covers content, never only
declared version strings. The same hash strengthens the pattern-clip cache key.
The internal `SharedInstructionCacheHits` counter lets tests check reuse. With
no shared cache, the processor uses a bounded in-memory cache, so tools and
tests run the same code.

This relies on S-101 portrayal being Lua only, as the bundled catalogue is,
which keeps the instructions independent of palette and scale. An XSLT S-101
catalogue would need the palette in the key; bump the processor's
`PortrayalContentFormatVersion` if you add it.

## See also

- [Loading datasets](../../docs/loading-datasets.md): open files, folders,
  ZIPs and exchange sets, and use processors.
- [Render images and map tiles](../../docs/embedding-the-renderer.md): draw
  portrayal output in your own map.
- [S-98 interoperability](../../docs/design/s98-interoperability.md): the
  design behind the layer ordering and suppression rules.
