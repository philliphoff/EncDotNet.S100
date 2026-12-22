---
name: s104-water-level
description: |
  Expert knowledge of IHO S-104 Water Level Information for Surface
  Navigation Product Specification. Covers HDF5-encoded water-level
  grids per time step and station time series, data coding formats,
  waterLevelTrend codes, uncertainty, vertical datum, time-step
  semantics, station-series writing (tide predictions), the SoundCharts
  water-level portrayal (station gauges, isolines) and chart-wide
  water-level adjustment. USE FOR: work in
  src/EncDotNet.S100.Datasets.S104, tests/EncDotNet.S100.Datasets.S104.Tests,
  S104* files in src/EncDotNet.S100.Datasets.Pipelines and
  tests/EncDotNet.S100.Pipelines.Tests, S104RenderingTests,
  S104DatasetReader, S104CoverageSource, S104CoverageStyle,
  S104StationSeriesWriter, S104TidePredictions, S104TimeSeriesSampler,
  WaterLevelCoverage, WaterLevelStation, WaterLevelValue. DO NOT USE FOR:
  S-102 bathymetry (use s102-bathymetry), S-111 currents (use
  s111-surface-currents), generic HDF5 (use s100-framework).
---

# S-104 Water Level expert

## Where the code lives
- `src/EncDotNet.S100.Datasets.S104/`: reader, `S104Dataset`,
  `S104StationSeriesDataset`, `WaterLevelCoverage`/`WaterLevelStation`/
  `WaterLevelValue`, `S104TimeSeriesSampler`, `S104CoverageSource`,
  `S104CoverageStyle` + `Symbols/`, `Writing/` (`S104StationSeriesWriter`,
  `S104GriddedWriter`, `S104TidePredictions`),
  `Validation/S104DatasetRules`. Its README is the reference, especially
  the Portrayal section.
- `src/EncDotNet.S100.Datasets.Pipelines/`: `S104DatasetProcessor`,
  `Sampling/S104CoverageSamplers`, `S104FeatureDescriber`,
  `Conversion/NetCdfWaterLevelConverter` (NetCDF → S-104).
- Tests: `tests/EncDotNet.S100.Datasets.S104.Tests/` (reader, writer,
  sampler); `tests/EncDotNet.S100.Pipelines.Tests/S104*.cs` (processor,
  `S104CoverageStyleTests`); `tests/EncDotNet.S100.VisualRegression.Tests/
  S104RenderingTests.cs` (baselines). Real data: `tests/datasets/S104/`.
- Design notes: `docs/design/chart-wide-water-level-adjustment.md` (S-104
  applied to S-101/S-102 depths and the safety contour),
  `docs/design/tide-predictions/`.

## Spec anchors
- Canonical: **S-104 Edition 2.0.0**
  (`docs/S-104_Water_Level_Information_For_Surface_Navigation_Ed_2.0.0.pdf`);
  older declared editions still read.
- S-100 Part 10c (HDF5, data coding formats); S-98 Annex C (depth
  adjustment).

## Review checklist
1. HDF5 names match the spec exactly (case-sensitive): values at
   `/WaterLevel/WaterLevel.NN/Group_NNN/values`; root carries
   `horizontalCRS`, `verticalDatum`, `issueDate`, `productSpecification`;
   the `WaterLevel` group / instances carry `dataCodingFormat`,
   `methodWaterLevelProduct`, `dataDynamicity`, `waterLevelTrendThreshold`,
   `numberOfTimes`, `timeRecordInterval`, `dateTimeOfFirstRecord`, grid
   georeferencing, and station `numberOfStations`/`stationIdentification`.
2. `dataCodingFormat` (S-100 Part 10c): 1 = fixed stations, time-major;
   2 = regular grid; 8 = fixed stations, station-major. The reader handles
   1, 2 and 8 (`ReadAny` → gridded or station series) and must reject
   others with `S100DatasetNotSupportedException`. Don't assume a grid.
3. Times come from each `Group_NNN/timePoint` (uneven axes occur), not
   from `dateTimeOfFirstRecord + i × timeRecordInterval`.
4. `waterLevelHeight` is float32 metres above the dataset's
   `verticalDatum` (surface it; don't assume MLLW); fill value `-9999`.
   `waterLevelTrend` is an enum (0 unknown/fill, 1 decreasing,
   2 increasing, 3 steady); accept any integer width (IC-ENC uses Int16).
   Never recompute trend client-side; preserve producer values.
5. `uncertainty`: per-record value overrides the instance dataset; −1.0
   means none (§10.2.2.4, Table 10-3).
6. Time-step semantics: `S104DatasetProcessor.WaterLevelTimeSemantics`
   (forecast, at-or-before) via `ITimeAwareDatasetProcessor`.
7. Station-series writing: `S104StationSeriesWriter` emits DCF 8; tide
   predictions use producer `ZZ01`, astronomical-prediction
   `dataDynamicity`, and a "not for navigation" `methodWaterLevelProduct`.
   A datum without an S-100 code throws.
8. Grid writing: `S104GriddedWriter` emits DCF 2 from an `S104Dataset`
   (one grid, one `WaterLevel.01`, uniform time step, EPSG:4326 only),
   2-D `values` [numPointsLatitudinal, numPointsLongitudinal], south row
   first; non-finite heights become `-9999`. Root and instance bounding boxes
   are the cell extent (half a spacing outside the outer points, rounded
   outward, clamped to ±90/±180), and no `dataOffsetCode` is written:
   §7.9.1 says don't encode it for data at grid points; code 5 would mean
   values at the centres of the cells between points, numPoints − 1 each
   way (§10.2.2.7 Note). Shares `Group_F`, value
   records and metadata checks with the station writer through
   `Writing/S104Encoding`. Both writers refuse a dataset without
   `issueTime`, `waterLevelTrendThreshold` (Table 12-1) or
   `dataDynamicity` (Table 12-3); `trendInterval` is optional. Writers
   refuse `dataDynamicity` 4 (hindcast), dropped from Table 12-10 in
   Ed 2.0.0; the reader still accepts it. Read leniently, write strictly.
9. Trends for writers: `Writing/S104WaterLevelTrends` (rise over
   `trendInterval` vs `waterLevelTrendThreshold`, shared with
   `S104TidePredictions`); `Derive`/`FromNeighbours` give 0 (unknown) where
   no neighbour has a height. NetCDF → S-104 is
   `NetCdfWaterLevelGrid` (Datasets.NetCdf) + `NetCdfWaterLevelConverter`
   (Datasets.Pipelines `Conversion`, errors as `GridConversionException`),
   called by `s100 s104 convert`: regular lat/lon grids (curvilinear grids
   and meshes only regridded on request, see 10), the vertical datum is
   required and never guessed, and heights are written as the file gives them
   unless `S104ConversionOptions.DatumOffset` (`--datum-offset`) moves them:
   offset = height of the file's datum above `verticalDatum`, written =
   file + offset; fill stays fill, trends come from unshifted heights; finite
   and |offset| ≤ `MaxDatumOffset` (20 m) or refused; recorded in
   `methodWaterLevelProduct` (no S-104 attribute for it). Gridded:
   `S104ConversionOptions.DatumOffsetGrid` (`DatumOffsetGrid`, read from
   NetCDF-CF by `NetCdfDatumOffsetGrid`; `--datum-offset-grid`,
   `--datum-offset-variable`), same convention, bilinear at each node written
   (longitudes modulo 360°; global grids wrap), exclusive with a non-zero
   constant. Strict on write: a node with a height outside the grid or next
   to a missing offset → `GridConversionError.DatumOffsetUnavailable` (count +
   first node), |sampled| > 20 m → `DatumOffsetOutOfRange`; fill nodes need
   none; method records file name (no folder), variable, bilinear and the
   applied range (`S104ConversionResult.DatumOffsets`). VDatum `.gtx` isn't
   read, and published grids may carry the opposite sign.
10. S-104 Ed 2.0.0 gridded water level is **DCF 2 only** (Table 10-1 "only
   one format (regularly-gridded data)"; Table 12-2 "only value 2"; Table
   12-9 lists only regularGrid; §10.2.2.6 Positioning "not used in this
   edition"). Annex D-2.1's "format 2, 3 or 7" and §11.2.3's dcf8 example
   contradict the tables; follow the tables. `S158-100-100_0214` reports any
   other format on an `S104Dataset` as Critical. So curvilinear/mesh model
   water level can't be written at its own points (unlike S-111 DCF 3). It's
   refused (`RegridRequiredException`, reason
   `NetCdfWaterLevelGrid.PointSetRefusal`) unless the caller opts in with
   `NetCdfWaterLevelGridOptions.RegridCellSize` (`s100 s104 convert
   --regrid --cell-size`, both required): `LinearRegridder` then interpolates bilinearly in
   curvilinear cells and barycentrically in the file's own mesh triangles
   (FVCOM `nv`, ADCIRC `element`, UGRID `face_node_connectivity`; no
   connectivity → refused, never triangulated) onto nodes at whole multiples
   of the cell size; no extrapolation, and a land (`mask_rho`) or fill corner
   gives fill. Weights are built once per file. The interpolation is recorded
   in `methodWaterLevelProduct` (Table 12-2 row 8); `interpolationType`
   (row 13) is the reader's method and stays nearest neighbour.
   `S104StationSeriesWriter`'s DCF 8 is an existing deviation from Table 12-2.

## Portrayal is SoundCharts' own, by design
IHO publishes no S-104 Ed 2.0.0 portrayal: the spec treats water levels
as input to ECDIS depth adjustment, not a visual layer.
`S104CoverageStyle` defines station gauges (rounded square with trend
chevron/dash/"?", plus signed height at 1:100 000 and larger) and dashed
surface isolines (0.5 m, or 0.25 m when the range is under 1 m) in one
ink colour per Day/Dusk/Night palette, labelled as SoundCharts
portrayal (`S100Products.S104Portrayal`).
- Do **not** invent an IHO-shaped PC: `src/EncDotNet.S100.Specifications/
  content/S104/2.0.0/pc/` stays `.gitkeep`-only until IHO publishes one.
- No colour fills, no red, green, magenta or depth blues: they compete
  with the ENC. Colour encodes neither trend nor height.
- Built with the `EncDotNet.S100.Portrayals.Application` toolkit: colours
  in `S104CoverageStyle.Palette` (`ApplicationPalette`), symbols as SVGs
  in `Symbols/` (`SymbolSet`), instructions from `StationSymbols` /
  `StationLabels` (`InstructionBuilder`). Don't add palette dictionaries
  or inline SVG strings back.
- Bump `S104CoverageStyle.StyleVersion` on any symbol or colour change so
  the tile disk cache drops old tiles; update `S104CoverageStyleTests`
  and the `S104RenderingTests` baselines.

## Pitfalls
- Grid points are sample points, each standing for the cell around it
  (§4.5.2, §7.9.1): the extent is `GridMetadata.CellExtent`, origin −
  spacing/2 … origin + (n − 0.5)·spacing, and a lookup is the nearest node
  out to that edge (`PassageGrid.FindCell`), never origin … origin + n·spacing
  nor the node box (#1849). `dataOffsetCode` (container, else instance)
  is reported as `S104Dataset.DataOffsetCode`. Only code 5 with a reduced
  `values` shape (numPoints − 1 each way, §10.2.2.7 Note; checked with
  `IHdf5Group.TryGetDatasetShape` via `Hdf5DataOffset`) moves the grid: the
  reader normalises it to the cell centres (origin + spacing/2, numPoints − 1,
  `WaterLevelCoverage.PointsAtCellCentres`), so samplers and renderers need
  nothing special. S-164 declares 5 with a full numPoints values array,
  S-102-style; that and every other code read as values at the grid points.
  Rules: `S158-100-100_0214` (Critical, code not 1 or 5, Table 12-2 row 14),
  `S104-R-1.4` (Info, code 5 read at the grid points; S-164 reports it).
- A file may hold several `WaterLevel.NN` instances; iterate.
- `S104TimeSeriesSampler` works on DCF 2 in geographic coordinates
  without reprojecting.
