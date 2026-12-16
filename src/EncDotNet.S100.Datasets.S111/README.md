# EncDotNet.S100.Datasets.S111

This package reads S-111 Surface Currents datasets from HDF5 files: current
grids per time step, and time series at stations or mesh nodes. It also draws
them as arrows with the S-111 portrayal catalogue and validates them against
the S-111 Edition 2.0.0 checklist. Reference it when you need current speeds
and directions directly. To open and render a dataset without wiring
catalogues yourself, use the [`EncDotNet.S100`](../EncDotNet.S100/README.md)
package instead.

## Install

```bash
dotnet add package EncDotNet.S100.Datasets.S111
dotnet add package EncDotNet.S100.Hdf5.PureHdf
```

`EncDotNet.S100.Hdf5.PureHdf` provides the HDF5 reader the example uses.

## Read a dataset

A file holds either a regular grid per time step or a series of values per
station. `ReadAny` returns whichever the file contains:

```csharp
using EncDotNet.S100.Datasets.S111;
using EncDotNet.S100.Hdf5.PureHdf;

using var file = PureHdfFile.Open("path/to/dataset.h5");

switch (S111DatasetReader.ReadAny(file))
{
    case S111DatasetData.GriddedCoverage gridded:
        foreach (SurfaceCurrentCoverage step in gridded.Dataset.Coverages.Take(3))
            Console.WriteLine($"{step.TimePoint:u}: {step.Values.Length} cells");
        break;

    case S111DatasetData.StationSeries stations:
        foreach (SurfaceCurrentStation station in stations.Dataset.Stations)
            Console.WriteLine($"{station.Identifier}: {station.NumberOfTimes} samples");
        break;
}
```

Speeds are in knots on every path, as S-111 encodes `surfaceCurrentSpeed`:
`SurfaceCurrentValue.Speed` for grids and `SurfaceCurrentStation.SpeedsKnots`
for stations. Nothing is converted on read. Directions are in degrees true,
the direction the current flows towards. For more, see
[Reading product data](../../docs/reading-product-data.md).

## Write a station series

`S111StationSeriesWriter.Encode` turns an `S111StationSeriesDataset` into an
S-111 Edition 2.0.0 file in data coding format 8 (time series at fixed
stations), the layout the reader reads back. It returns an HDF5 tree
(`Hdf5WriteGroup`, in `EncDotNet.S100.Core`); `PureHdfWriter` in
`EncDotNet.S100.Hdf5.PureHdf` writes it out.

To write tidal current predictions for a station,
`S111CurrentPredictions.CreateDataset` runs a current predictor from
[`EncDotNet.S100.Tides`](../EncDotNet.S100.Tides/README.md#predict-tidal-currents)
and fills in the dataset:

```csharp
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S111.Writing;
using EncDotNet.S100.Hdf5.PureHdf;

// A predictor from the Tides package, or from TideStationCatalogue.TryCreateCurrentPrediction.
var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
var dataset = S111CurrentPredictions.CreateDataset(
    predictor,
    "PUG1701_33",
    "Deception Pass (Narrows)",
    new GeoPosition(48.40619, -122.64312),
    depthMeters: 5.49,
    startUtc: start,
    endUtc: start.AddDays(7),
    step: TimeSpan.FromMinutes(6),
    issuedUtc: DateTime.UtcNow);

PureHdfWriter.Write(
    S111StationSeriesWriter.Encode(dataset),
    S111CurrentPredictions.FileName("PUG1701_33"));   // 111ZZ01PUG170133.h5
```

A predicted dataset isn't an official product, and says so, as predicted
S-104 does: producer code `ZZ01`, `typeOfCurrentData` 3 (astronomical
prediction), and a `methodCurrentsProduct` that names the station and says
the data is a harmonic prediction, not an official product and not for
navigation. `S111CurrentPredictions.IsPrediction` recognises it. Speeds are
knots and directions degrees true; the depth, when known, is written as
`surfaceCurrentDepth`, negative below the sea surface, with `depthTypeIndex`
1 (height or depth) and `verticalDatum` 48 (sea surface), as S-111 Edition
2.0.0 Table 12-1 and Table 12-11 give them. `dataDynamicity` is 2
(astronomical prediction); `typeOfCurrentData` 3 is kept for Edition 1
readers.

## Write a gridded dataset

`S111GriddedWriter.Encode` turns an `S111Dataset` into an S-111 Edition 2.0.0
file in data coding format 2 (regular grid): one `Group_NNN` per time step,
each with a 2-D `values` array, south row first. It shares the root, feature
information and feature type encoding with the station-series writer.
`NetCdfCurrentConverter` in
[`EncDotNet.S100.Datasets.Pipelines`](../EncDotNet.S100.Datasets.Pipelines/README.md#convert-netcdf-currents-to-s-111)
builds the dataset from NetCDF model output, and `s100 s111 convert` calls it.

```csharp
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S111;
using EncDotNet.S100.Datasets.S111.Writing;
using EncDotNet.S100.Hdf5.PureHdf;

var dataset = new S111Dataset
{
    IssueDate = "20260301",
    IssueTime = "110000Z",
    DataDynamicity = 5,                      // hydrodynamic forecast
    DepthTypeIndex = 1,                      // height or depth
    SurfaceCurrentDepth = -1.5f,             // 1.5 m below ...
    VerticalDatum = (int)VerticalDatum.SeaSurface, // ... the sea surface
    Coverages = coverages,                   // one SurfaceCurrentCoverage per time step
};

PureHdfWriter.Write(S111GriddedWriter.Encode(dataset), "111ZZ00EXAMPLE.h5");
```

The writer reads leniently written data strictly: it refuses, with an
`ArgumentException`, what Edition 2.0.0 doesn't allow:

- A data coding format other than 2, or a CRS other than EPSG:4326.
- A missing `issueDate`, `issueTime`, `depthTypeIndex`,
  `surfaceCurrentDepth` or `dataDynamicity` (Table 12-1, Table 12-3), a
  `dataDynamicity` outside 1 to 10 (Table 12-10), or a depth type other than
  1 or 2 (Table 12-11).
- For `depthTypeIndex` 1, no `verticalDatum` or one that isn't an S-100
  vertical datum code; for 2 (layer average), a thickness that isn't
  positive.
- Grids that differ between time steps, a `startSequence` other than `0,0`,
  or local times.
- Time steps that aren't even, whole seconds and at most 65,535 s
  (`timeRecordInterval`).
- A speed outside 0 to 99 knots, a direction outside 0 up to 360 degrees, or
  one of the two missing without the other (Table 10-3, Annex A). A node
  with both missing (NaN) is written as the fill value, −9999.

It writes `Group_F` with the units `knot` and `degree` and the bounds of
Table 10-3, `commonPointRule` 3, `interpolationType` 10, `sequencingRule`
linear along `longitude,latitude`, and `minDatasetCurrentSpeed` and
`maxDatasetCurrentSpeed` as 64-bit floats, −1 when unknown (Table 12-2).
The root and instance bounding boxes are the grid's cell extent: half a
spacing outside the outer grid points, rounded outward to 32-bit floats and
kept within latitudes −90 to 90 and longitudes −180 to 180. Each grid point
is the sample point of a neighbourhood half a cell in each direction (§7.9),
and this is the extent the reader reports. The writer writes no
`dataOffsetCode`: §7.9 says it should not be encoded for data at the grid
points, and code 5 (barycentre of cell) is for data at the centres of the
cells between grid points, one fewer each way than the grid points.

PureHDF's writer needs runtime code generation, so writing works in a
trimmed application but not under NativeAOT. Reading works under both.

## Write an ungeorectified grid

`S111UngeorectifiedGridWriter.Encode` turns an `S111StationSeriesDataset`
with `DataCodingFormat` 3 into an S-111 Edition 2.0.0 file in data coding
format 3 (ungeorectified grid): the points of a curvilinear grid or an
unstructured mesh, at the model's own positions. S-111 defines an
ungeorectified grid as one whose node positions can't be calculated from
other nodes, curvilinear and triangular grids among them (clause 3,
Table 10-1). `NetCdfCurrentConverter` builds the dataset from ROMS, FVCOM and
UGRID model output, and `s100 s111 convert` calls it.

The file has:

- `SurfaceCurrent.01/Positioning/geometryValues`: one compound
  (`longitude`, `latitude`) per node, in the order of `Stations`
  (§10.2.2.6, Table 10-4; S-100 Part 10c Table 10c-16).
- One `Group_NNN` per time, each with its `timePoint` and a 1-D `values`
  array of (`surfaceCurrentSpeed`, `surfaceCurrentDirection`), one per node
  (§10.2.2.5, Table 10-5: numROWS = numberOfNodes, numCOLS = 1).
- `numberOfNodes` on the instance (Table 12-3), and `timeRecordInterval`
  only when the times are evenly spaced, whole seconds and at most 65,535 s;
  the attribute is optional, and each group's `timePoint` gives its time.
- `commonPointRule` 3 (high) and `interpolationType` 10 (discrete), as
  Table 12-2 gives them for format 3. The root, depth and `Group_F` are as for
  the gridded writer.

The reader reads it back as an `S111StationSeriesDataset` with one station
per node (`SurfaceCurrent.01:Node_NNN`), the processor validates it with the
station rules, and the portrayal draws an arrow at each node, thinned point by
point (§9.3.3).

The writer refuses, with an `ArgumentException`, a data coding format other
than 3, a CRS other than EPSG:4326, missing metadata as for the gridded
writer, no nodes, nodes that don't share the same times (UTC, whole seconds,
increasing), invalid positions, and speeds or directions out of range. A node
with both values missing (NaN) at a time is written as the fill value.

## Main types

- **`S111Dataset`**: a gridded dataset, with its horizontal CRS, depth, data
  coding format and one coverage per time step.
- **`S111GriddedWriter`**, **`S111UngeorectifiedGridWriter`** and
  **`S111StationSeriesWriter`** (namespace
  `EncDotNet.S100.Datasets.S111.Writing`): write data coding formats 2, 3
  and 8.
- **`S111DatasetReader`**: reads data coding formats 1, 2, 3 and 8. It reads
  `dataDynamicity`, `depthTypeIndex` and `verticalDatum` as the file gives
  them, Edition 1 codes included. For
  format 1, each `Group_NNN/timePoint` is the timestamp, and the time-major
  values are transposed into per-node series. The reader ignores instance
  cadence metadata that conflicts with those timestamps, which occurs in
  production IC-ENC files.
- **`S111ReadOptions`**: read options. `DeferValueReads` reads the values of
  each time step only when you first use them, for format 2 grids. See
  [Read values on demand](#read-values-on-demand).
- **`SurfaceCurrentCoverage`**, **`SurfaceCurrentValue`** and
  **`SurfaceCurrentStation`**: a grid at one time step, its values, and one
  station's series.
- **`S111CoverageSource`**: the `ICoverageSource` for the coverage pipeline.
  `AtTime` returns a copy at another time step without moving this one, so
  a pick at one time can run beside a render at another.
  `Metadata.NativeExtent` is the area the grid's cells cover. Values are at
  the grid points and the origin is the south-western point (S-111 Ed 2.0.0
  §4.5.2), and each point stands for a neighbourhood half a cell in each
  direction (§7.9). So the extent runs from `origin − spacing / 2` to
  `origin + (numPoints − 0.5) × spacing` on each axis
  (`GridMetadata.CellExtent`). `S111DatasetReader.ReadMetadata`, the processor's
  metadata and the catalog's dataset bounds report the same box, and a pick
  or `sample` finds the nearest grid point anywhere inside it.
  `S111Dataset.DataOffsetCode` reports a `dataOffsetCode` from the
  `SurfaceCurrent` container or else an instance. Code 5 with a `values` array one
  row and one column smaller than `numPointsLatitudinal` by
  `numPointsLongitudinal` is the cell-centre form (§7.9; S-104 Ed 2.0.0
  §10.2.2.7, Note): the reader reads the cell centres as the grid, with the
  origin moved half a spacing north-east and one point fewer each way, and
  sets `SurfaceCurrentCoverage.PointsAtCellCentres`. The extent is then the declared grid
  points' box. It checks the first time step's `values` shape without
  reading the values, so deferred reads stay deferred. Any other code or shape is read
  with the values at the grid points: the S-164 test datasets declare 5
  with a value at every grid point, as S-102 does, so they read as before.
- **`S111PortrayalCatalogue`**: the arrow portrayal. See
  [Portrayal](#portrayal).
- **`S111SpeedBandReader`**: reads the nine speed bands and three scale
  constants from the bundled `Rules/select_arrow.xsl`.

The `S111DatasetProcessor` that renders, samples and validates a dataset is in
[`EncDotNet.S100.Datasets.Pipelines`](../EncDotNet.S100.Datasets.Pipelines/README.md).

## Read values on demand

With `DeferValueReads`, the reader reads only the instance metadata up front:

```csharp
var data = S111DatasetReader.ReadAny(file, new S111ReadOptions { DeferValueReads = true });
```

Each time step's `values` compound is read the first time you access it. Time
points are calculated as `dateTimeOfFirstRecord` + i × `timeRecordInterval`
(S-111 Edition 2.0.0 §10.2.6), so opening the file doesn't read every
`Group_NNN`. `SurfaceCurrentCoverage.Values` decodes the array under a lock on
first access and keeps it. Deferral applies to format 2 grids. Station series
(formats 1, 3 and 8) are always read in full.

Keep the file open while you use deferred values. `S111DatasetProcessor`
defers format 2 reads, so it keeps the HDF5 file or stream open and implements
`IDisposable`. Dispose the processor to release the file. A processor for a
station series reads everything and closes the file straight away.

## Portrayal

`S111PortrayalCatalogue` uses the IHO portrayal catalogue bundled in
`content/S111/2.0.0/pc/` of `EncDotNet.S100.Specifications`:

- **Speed bands and scale constants** come from `Rules/select_arrow.xsl`.
  `S111SpeedBandReader` parses it on first use, and each catalogue instance
  caches the result. The stylesheet defines the nine
  `SurfaceCurrentSpeedBand{N}` ranges, which map to colour tokens `SCBN{N}` and
  SVG symbols `SCAROW0{N}`, and the `scaleFloor`, `scaleCeiling` and
  `scaleFactorIntermediate` variables. None of these values are in C#.
- **Day, Dusk and Night palettes** come from `ColorProfiles/colorProfile.xml`.
  `SwitchPaletteAsync(PaletteType)` selects one, and `ResolveSymbolScheme` and
  `ActivePalette` reflect the change straight away. Call it before
  `ResolveSymbolScheme`, which needs the speed bands it loads.

`ResolveColorScheme` returns `null`: the catalogue defines arrows only, with no
`<coverageFill>` instruction for `surfaceCurrentSpeed`. A colour fill
synthesised from the speed bands would hide the S-101 chart underneath. Each
band's colour travels with its arrow SVG through the `fSCBN{N}` CSS class, and
`MapsuiCoverageArrowRenderer` resolves that token against the active palette.

### Arrows

Every data coding format is drawn with the catalogue's `SCAROW` arrows:

- Format 2 grids go through `MapsuiCoverageArrowRenderer` in the viewer and
  `SkiaCoverageArrowRenderer` in headless rendering (`s100 render`).
- Station series and ungeorectified meshes (formats 1, 3 and 8) go through the
  glyph sub-layer of `S111DatasetProcessor`.

Both draw one symbol per node that survives thinning, rasterised at screen DPI
so arrows stay sharp and keep the same on-screen size at every zoom (S-111
§9.2.4 sizes arrows in millimetres on the display). Opening an S-111 dataset
needs the S-111 portrayal catalogue; there's no fallback symbology without it.

### Conformance to the specifications

How this package follows S-111 Edition 2.0.0, its portrayal catalogue, and
S-98 Edition 2.0.0:

| Rule | Source | Implementation |
|---|---|---|
| Arrow shape, pivot at the symbol's centre, black border | §9.2.1, Figure 9-1, Annex H Rule 1 | The bundled `SCAROW01`–`09.svg`, centred on the node. |
| Direction is where the current flows towards, clockwise from true north | §9.2.2, Rule 7 | Rotation is `surfaceCurrentDirection` (clockwise) on a north-up Mercator display, and turns with a rotated map. |
| Nine speed bands, each with a symbol and colour token `SCBN1`–`9` | §9.2.3, Rules 3 and 5, `select_arrow.xsl` | Bands are read from `select_arrow.xsl`; colours come from the active palette in `colorProfile.xml`. |
| Day, dusk and night colours from the portrayal catalogue | Rule 4, Annex F | `SwitchPaletteAsync`. Composite rendering (`--layer`) uses the palette too. |
| Size `H = Href · min(max(Slow, S), Shigh) / Sref` (Href 10 mm, Sref 5 kn, Slow 2 kn, Shigh 13 kn), the same for every data source | §9.2.4, Eqn 9.1, Rule 6 | The catalogue's scale factors, 0.40, 0.20 × S and 2.60, times the 10 mm arrow, for every data coding format. |
| No arrow when speed or direction is null | Rule 2 | Fill values and `NaN` are skipped on every path. |
| Fewer symbols when zoomed out | S-98 §13.1, S-111 §9.3.2 | Zoom-dependent thinning on every path (below). |
| Regular grids: every n-th row and column, `n = 1 + fix(Lsmax / (D · Rmax))`, seeded so the largest vector is drawn | §9.3.2 Eqn 9.2/9.3, Annex H Rule 11, S-98 Appendix G-1.1 | `SymbolThinning.ThinGrid`, with `D` the on-screen cell diagonal and `Lsmax` the largest arrow in the displayed field. |
| Irregular data and ungeorectified grids: remove overlapping points one by one, or use an implementer's method | §9.3.2, §9.3.3 | `SymbolThinning.ThinPoints`. |
| No spatial interpolation when zoomed in | §9.3.1 | Arrows are drawn only at nodes, so zooming in shows fewer arrows. |
| Viewing group 33060, display plane UnderRadar, drawing priority 10 | `SurfaceCurrent.xsl` | Arrows for every format go to the `DynamicArrows` plane at priority 10. S-98 names no plane for arrows (Main §9.2.1 layer 6 only ranks surface currents as on-demand data), so this plane is this package's choice. |

### Implementation choices

Where the specifications leave a choice to the implementer:

- **`Rmax` = 0.5** (`SymbolThinning.DefaultMaxSymbolToSpacingRatio`) for grids
  and points. This is the value S-111 and S-98 recommend. The drawn cell
  diagonal is then at least twice the largest arrow, so arrows don't overlap.
- **Seed point.** The thinning lattice is seeded at the fastest current among
  the largest arrows in view, not at the first largest arrow in row order. The
  two only differ in breaking ties: below 2 kn every arrow has the `Slow` size,
  so a seed in row order would make the lattice jump whenever panning changed
  the top-left cell. S-98 G-1.1 allows adapting the seed.
- **Displayed field.** `Lsmax` and the seed are taken over the view grown by
  half the largest arrow, so arrows whose pivot is slightly off screen still show.
- **Point clearance.** S-111 §9.3.2 doesn't define "overlap". A kept arrow of
  length `L` (the longer of the pair) clears a radius of `L / (Rmax · √2)`,
  the nearest-neighbour spacing of a thinned square grid. Meshes and grids
  therefore thin to the same minimum spacing, about 1.41 arrow lengths, and
  arrows don't overlap. Points are visited fastest first. Thinning runs over
  every node, not only the visible ones, so the selection changes with zoom but
  not while panning.
- **Millimetres to pixels.** Arrow lengths are converted at 96 DPI
  (`SymbolThinning.PixelsPerMillimetre`), the scale at which Mapsui and
  Svg.Skia rasterise the SVGs, which are sized in millimetres.
- **Symbol scale.** `RenderContext.SymbolScale` multiplies `Href`. It's the
  **Symbol Scale** setting in SoundCharts and `--symbol-scale` in `s100
  render`. Annex H Rule 12 suggests letting the user choose `Href` and `Sref`.
  Thinning uses the scaled length, so larger arrows are also spaced further
  apart.
- **No extra transparency.** §9.2.6 asks for alpha 0.4 at dusk and 0.2 at
  night over an ENC. The catalogue's dusk and night colours already include
  Annex F's luminance reduction, and Rule 4 says to use the catalogue colours,
  so no extra alpha is applied. Applying both would make night arrows almost
  invisible.
- **Speed 0.** Band 1 is `[0.00, 0.50)` in `select_arrow.xsl`, so a node with
  a speed of exactly 0 is drawn with the band 1 arrow, in its encoded
  direction.

## Validation

The bundled rule pack, `EncDotNet.S100.Datasets.S111.Validation.S111SurfaceCurrentRules.Default`,
checks an `S111Dataset` against the S-111 Edition 2.0.0 checklist and returns a
`ValidationReport`. `S111DatasetProcessor.Validate()` runs it for you. To run it
directly:

```csharp
using EncDotNet.S100.Datasets.S111.Validation;

var report = S111SurfaceCurrentRules.Default.Run(dataset);
foreach (var finding in report.Findings)
    Console.WriteLine($"{finding.RuleId} {finding.Severity}: {finding.Message}");
```

| Rule ID | Severity | Checks |
|---------|----------|--------|
| `S111-R-1.1` | Error | Each coverage's `Values.Length` equals `NumPointsLatitudinal × NumPointsLongitudinal`. A cell-centre grid (code 5, one row and one column fewer) passes, since the reader reads it at the cell centres. |
| `S111-R-1.3` | Warning | `DataOffsetCode`, when set, is 1 (lower left) or 5 (barycentre of cell); other cell corners aren't allowed (Table 12-2 row 14). |
| `S111-R-1.4` | Info | A grid that declares `DataOffsetCode` 5 has (`numPointsLatitudinal` − 1) × (`numPointsLongitudinal` − 1) values at the cell centres. One finding per instance read at its grid points instead; the S-164 test datasets and NOAA's S-104 files report it. |
| `S111-R-2.1` | Warning | `Coverages` are in strictly increasing `TimePoint` order, and the intervals between them are within ±10% of the median interval. |
| `S111-R-3.1` | Warning | `SurfaceCurrentDepth`, when set, is within 1500 m of its reference level. Depths below the sea surface are negative (`depthTypeIndex`). |
| `S111-R-3.2` | Warning | `TypeOfCurrentData`, when set, is in the S-111 enumeration 1–6. |
| `S111-R-4.1` | Warning | Speeds other than the fill value are within [0, 15] m/s (about 29 kn), after converting from knots. Fill values, `NaN` and ±`Infinity` are skipped. |
| `S111-R-4.2` | Error | Directions other than the fill value are within [0, 360) degrees true. |
| `S111-PROJ-SCHEMA` | Error | The HDF5 dataset failed schema parsing inside `Validate()`. |
| `S111-PROJ-UNSUPPORTED` | Error | The reader raised `S100DatasetNotSupportedException` inside `Validate()`. |
| `S111-STATION-SHAPE` | Error | A station's timestamps, speeds, directions and declared sample count disagree. |
| `S111-STATION-TIME` | Error | A station's explicit timestamps aren't strictly increasing. |
| `S111-STATION-SPEED` | Error | A station has a negative or non-finite speed. |
| `S111-STATION-DIRECTION` | Error | A station has a direction outside 0–360 degrees. |

There's no `S111-R-1.2`: the `dataOffsetCode` rules take the same ids as the
S-104 pack's, `R-1.3` and `R-1.4`.

`S111DatasetProcessor` checks station series itself with the `S111-STATION-*`
rules, because the rule pack works on gridded `S111Dataset`s. `S111-R-2.1`
uses the same time-axis checks as the S-104 rule pack, so the two
time-varying products are checked the same way.

For the validation API and your own rules, see
[Custom catalogues and validation](../../docs/catalogues-and-validation.md).

## See also

- [Reading product data](../../docs/reading-product-data.md): read grids and
  station series for S-111 and S-104.
- [Command-line rendering](../../docs/cli.md): render S-111 time steps with
  `s100 render`.
- [S-98 interoperability](../../docs/design/s98-interoperability.md): how
  arrows are layered with other products.
