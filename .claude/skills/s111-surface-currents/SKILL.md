---
name: s111-surface-currents
description: |
  Expert knowledge of IHO S-111 Surface Currents Product Specification.
  Covers HDF5-encoded current speed/direction grids per time step and
  station/mesh time series, data coding formats, deferred value reads,
  station-series writing (current predictions), and the IHO arrow
  portrayal (speed bands, arrow sizing, thinning). USE FOR: work in
  src/EncDotNet.S100.Datasets.S111, tests/EncDotNet.S100.Datasets.S111.Tests,
  S111* files in src/EncDotNet.S100.Datasets.Pipelines and
  tests/EncDotNet.S100.Pipelines.Tests, coverage arrow renderers,
  S111DatasetReader, S111CoverageSource, S111PortrayalCatalogue,
  S111SpeedBandReader, S111StationSeriesWriter, S111GriddedWriter,
  S111UngeorectifiedGridWriter, S111CurrentPredictions, NetCdfCurrentGrid, NetCdfCurrentConverter,
  `s100 s111 convert`, SymbolThinning. DO NOT USE FOR: S-104 water levels (use
  s104-water-level), S-102 bathymetry (use s102-bathymetry), generic
  HDF5 (use s100-framework).
---

# S-111 Surface Currents expert

## Where the code lives
- `src/EncDotNet.S100.Datasets.S111/`: `S111DatasetReader`,
  `S111ReadOptions`, `S111Dataset`, `S111StationSeriesDataset`,
  `SurfaceCurrentCoverage`/`Value`/`Station`, `S111CoverageSource`,
  `S111PortrayalCatalogue`, `S111SpeedBandReader`, `Writing/`
  (`S111StationSeriesWriter`, `S111GriddedWriter`,
  `S111UngeorectifiedGridWriter`, shared `S111Encoding`,
  `S111CurrentPredictions`),
  `Validation/S111SurfaceCurrentRules`. Its README is the reference,
  including the spec conformance table for arrows.
- `src/EncDotNet.S100.Datasets.Pipelines/`: `S111DatasetProcessor`,
  `Sampling/S111CoverageSamplers`, `S111FeatureDescriber`.
- Arrow renderers: `MapsuiCoverageArrowRenderer` (viewer),
  `SkiaCoverageArrowRenderer` (headless); `SymbolThinning`.
- Portrayal catalogue: `src/EncDotNet.S100.Specifications/content/S111/2.0.0/pc/`
  (`Rules/select_arrow.xsl`, `ColorProfiles/colorProfile.xml`, `SCAROW` SVGs).
- Tests: `tests/EncDotNet.S100.Datasets.S111.Tests/`;
  `tests/EncDotNet.S100.Pipelines.Tests/S111*.cs`. Real data:
  `tests/datasets/S111/`.

## Spec anchors
- Canonical: **S-111 Edition 2.0.0**
  (`docs/S-111_Surface_Currents_Ed_2.0.0.pdf`), §9 portrayal, Annex H
  rules; S-98 §13.1 / Appendix G-1.1 (thinning); S-100 Part 10c (HDF5).

## Review checklist
1. HDF5 names match the spec exactly (case-sensitive): values at
   `/SurfaceCurrent/SurfaceCurrent.NN/Group_NNN/values`; root carries
   `horizontalCRS` (older `horizontalDatumValue` fallback), `issueDate`,
   `productSpecification`; the group / instances carry
   `dataCodingFormat`, `methodCurrentsProduct`, `typeOfCurrentData`,
   `surfaceCurrentDepth`, `numberOfTimes`, `timeRecordInterval`,
   `dateTimeOfFirstRecord`, grid georeferencing, station metadata.
2. `dataCodingFormat` (S-100 Part 10c): 1 = fixed stations, time-major;
   2 = regular grid; 3 = ungeorectified grid; 8 = fixed stations,
   station-major. The reader handles 1, 2, 3 and 8 and must reject
   others with `S100DatasetNotSupportedException`. Don't assume a grid.
3. `surfaceCurrentSpeed` is float32 **knots** on every path (nothing
   converted on read); `surfaceCurrentDirection` is float32 degrees true,
   **"going to"** (oceanographic, §9.2.2). Say so in XML docs where the
   value is exposed. Fill value `-9999`.
4. Times: DCF 2 uses `dateTimeOfFirstRecord + i × timeRecordInterval`
   when both are present (so deferred reads needn't open every group),
   otherwise each `Group_NNN/timePoint`; DCF 1 always uses `timePoint`,
   ignoring conflicting instance cadence (seen in IC-ENC files).
5. `S111ReadOptions.DeferValueReads` (DCF 2 only) keeps the HDF5 file
   open; `S111DatasetProcessor` is then `IDisposable`, so dispose it.
6. Portrayal is the IHO catalogue: speed bands and scale constants come
   from `select_arrow.xsl`, never C# constants; `ResolveColorScheme`
   returns `null` (arrows only, no speed-band fill over the ENC). No
   extra dusk/night alpha (catalogue colours already include it).
7. Handle 0/360° wrap-around when interpolating or aggregating directions.

## Writing and conversion checklist
1. Write strictly, read leniently: `S111GriddedWriter` (DCF 2),
   `S111UngeorectifiedGridWriter` (DCF 3) and `S111StationSeriesWriter` (DCF 8)
   refuse values Ed 2.0.0 doesn't allow (speed 0–99 kn, direction [0, 360),
   both-or-neither missing, mandatory Table 12-1/12-3 attributes); the reader
   accepts other editions' codes.
2. Shared encoding lives in `S111Encoding`; change the writers together.
   `S111GriddedWriter`'s root and instance bounding boxes are the cell
   extent (`S111Encoding.CellBounds`: half a spacing outside the outer
   points, rounded outward, clamped to ±90/±180); no `dataOffsetCode` is
   written (§7.9: not encoded for data at grid points; code 5 means values
   at the centres of the cells between points, one fewer each way). DCF 3
   and station writers keep the box of their points.
3. NetCDF → S-111 (`NetCdfCurrentGrid` + `NetCdfCurrentConverter`,
   `s100 s111 convert`): direction is `atan2(u, v)` toward, calm = 0;
   CF `_from_direction` gets +180°; speeds to knots (m/s, cm/s, km/h, kn).
   The level is never guessed: shallowest z-level, the `Depth` named, or a
   single level whose depth is known; sigma/s-levels are refused (exit 4)
   unless a level is at s = 0 (CF Appendix D: the free surface) — ROMS
   `s_rho` and FVCOM `siglay` are layer centres, never the surface;
   an unknown single-level depth is `GridConversionError.UnknownDepth` (exit 2).
4. Grid shape decides the DCF (S-111 Ed 2.0.0 Table 10-1, clause 3
   "ungeorectified grid" includes curvilinear and triangular grids): regular
   lat/lon → DCF 2; curvilinear (ROMS 2-D lat/lon) or mesh (FVCOM, UGRID) →
   DCF 3 at the model's own points, never interpolated. DCF 3 = one
   `Positioning/geometryValues` (longitude, latitude) per node, 1-D `values`
   per `Group_NNN`, `numberOfNodes`, `interpolationType` 10,
   `commonPointRule` 3 (§10.2.2.5–6, Tables 10-4, 10-5, 12-2, 12-3). DCF 7
   (TIN) isn't allowed in S-111 (Table 12-2).
5. Grid-relative velocity (`sea_water_x/y_velocity`, ROMS staggered u/v) is
   turned by `angle`: east = u cos θ − v sin θ, north = u sin θ + v cos θ.
   ROMS staggered u/v are averaged to inner rho points only for the standard
   shapes (u M×(L−1), v (M−1)×L) with `angle`; anything else is refused,
   never mixed. `mask_rho` 0 drops a point; points missing at every time
   are dropped; `--bbox` keeps points inside the box.
6. Round-trip tests run `S111SurfaceCurrentRules.Default` (DCF 2) or
   `S111DatasetProcessor.Validate()` (DCF 3, station rules) and expect no
   findings. Fixtures: `tests/_shared/NetCdfFixtures.cs`
   (`CurvilinearCurrentFile`, `FvcomCurrentFile`, `WriteUgridCurrentNetCdf3`).

## Pitfalls
- Grid points are sample points, each standing for the cell around it
  (§4.5.2, §7.9); arrows are drawn at the points, but the extent is
  `GridMetadata.CellExtent` (origin − spacing/2 … origin + (n − 0.5)·spacing),
  which is also the frame for the S-98 rule hiding model current arrows, and
  a lookup is the nearest node out to that edge (`PassageGrid.FindCell`)
  (#1849). `dataOffsetCode` (container, else instance) is reported as
  `S111Dataset.DataOffsetCode`. Only code 5 with a reduced `values` shape
  (numPoints − 1 each way; §7.9 defers to §10.2.2.7, whose S-104 Note states
  it) moves the grid: the reader, deferred path and `ReadMetadata` included,
  normalises it to the cell centres (origin + spacing/2, numPoints − 1,
  `SurfaceCurrentCoverage.PointsAtCellCentres`) from the first step's shape
  (`IHdf5Group.TryGetDatasetShape`), without reading values. S-164 declares
  5 with a full numPoints values array, S-102-style; that reads as values at
  the grid points. Rules: `S111-R-1.3` (Warning, code not 1 or 5), `S111-R-1.4`
  (Info, code 5 read at the grid points; S-164 reports it).
- A file may hold several `SurfaceCurrent.NN` instances; iterate.
- Speed 0 is still drawn with the band-1 arrow in its encoded direction.
- Predicted datasets use producer `ZZ01`, `dataDynamicity` 2 (and
  `typeOfCurrentData` 3 for Ed 1.x readers), and a "not for navigation"
  `methodCurrentsProduct`; depth is negative below the surface.
- **Edition 1.x vs 2.0.0 depth codes.** Ed 2.0.0 Table 12-11:
  `depthTypeIndex` 1 = height or depth (upward axis, negative below the
  datum, needs `verticalCS` 6499, `verticalDatumReference` 1 and
  `verticalDatum`), 2 = layer average (positive thickness).
  `verticalCoordinateBase` must be 2 (verticalDatum). NOAA's Ed 1.0 files
  write 2 for a depth below the surface. Writers emit Ed 2.0.0 (depth
  below the sea surface = type 1 from `verticalDatum` 48); the reader keeps
  whatever the file says. `Group_F` units are `knot` and `degree`, upper
  99.00 / 359.9 (Table 10-3); min/max dataset speeds are float64, −1 unknown.
- `dataDynamicity` (Ed 2.0.0, instance, Table 12-10) replaced
  `typeOfCurrentData`; S-111 keeps 4 (hindcast), unlike S-104 Ed 2.0.

