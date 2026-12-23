---
name: s102-bathymetry
description: |
  Expert knowledge of IHO S-102 Bathymetric Surface Product Specification
  (HDF5-encoded depth/uncertainty grids). Covers BathymetryCoverage
  instances, depth/uncertainty compound values, the 1,000,000f fill
  value, grid georeferencing, CRS handling (often UTM), the Lua-driven
  depth-band portrayal, safety contour / coverage limit lines, relief
  shading and water-level adjustment of the surface. USE FOR: work in
  src/EncDotNet.S100.Datasets.S102, S102* files in
  src/EncDotNet.S100.Datasets.Pipelines (S102DatasetProcessor,
  S102DepthLines, S102Relief, S102DepthAdjuster, S102CoverageSampler),
  S102* tests in tests/EncDotNet.S100.Pipelines.Tests, tools/RenderS102,
  S102DatasetReader, S102CoverageSource, S102PortrayalCatalogue, depth
  shading, reviewing for S-102 spec compliance. DO NOT USE FOR: S-104
  water levels (use s104-water-level), S-111 currents (use
  s111-surface-currents), generic HDF5 access (use s100-framework).
---

# S-102 Bathymetric Surface expert

## Where the code lives
- `src/EncDotNet.S100.Datasets.S102/`: `S102DatasetReader`, `S102Dataset`,
  `BathymetryCoverage`, `BathymetryValue`, `S102CoverageSource`,
  `S102PortrayalCatalogue`, `Validation/S102DatasetRules`. Its README is
  the reference for portrayal, downsampling and validation rules.
- `src/EncDotNet.S100.Datasets.Pipelines/`: `S102DatasetProcessor`,
  `S102DepthProbe`, `Portrayal/S102DepthLines` (safety contour and
  coverage limit), `Portrayal/S102Relief`, `Portrayal/S102DepthAdjuster`,
  `Sampling/S102CoverageSampler`.
- Generic coverage pipeline: `src/EncDotNet.S100.Core/Pipelines/Coverage/`
  (`CoveragePipeline`, `ICoverageRenderer`, `ReliefShading`); rasterising
  and reprojection in `src/EncDotNet.S100.Renderers.Skia/`
  (`SkiaCoverageRenderer`, `Scene/CoverageLayerLowering`).
- Portrayal catalogue: `src/EncDotNet.S100.Specifications/content/S102/3.0.0/pc/`
  (`BathymetryCoverage.lua`, `ColorProfiles/colorProfile.xml`).
- Writing and conversion: `Writing/` (`S102DatasetWriter`, `S102GridCrop`,
  `S102VerticalDatumNames`), `Bag/` (`BagReader`, `BagSurface`: a
  single-resolution BAG to `S102Dataset`) and `Grids/` (`EsriAsciiGridReader`,
  `XyzReader`/`XyzScan`, `SoundingBinner`: text grids and scattered
  soundings to a `SurveyGrid`; `GeoTiffReader`/`GeoTiffGrid`: a managed
  GeoTIFF reader of one band at a time, chunky or planar, plus an optional
  uncertainty band into `SurveyGrid.Uncertainty`, with internal
  `TiffImage`, `TiffCodecs` and `GeoKeys`), driven by `s100 s102 convert`. Binning defaults to the
  shoalest sounding per cell; never interpolate empty cells.
- Tests: `tests/EncDotNet.S100.Datasets.S102.Tests` (writer, BAG reader,
  `Grids/`; synthetic BAGs from `tests/_shared/BagFixtures.cs`, synthetic
  GeoTIFFs from `tests/_shared/TiffFixtures.cs`) and
  `tests/EncDotNet.S100.Pipelines.Tests/S102*.cs`.
  Real data: `tests/datasets/S102/`.
- CLI tool: `tools/RenderS102/`.
- Design notes: `docs/design/s102-relief/`,
  `docs/design/chart-wide-water-level-adjustment.md`.

## Spec anchors
- Canonical: **S-102 Edition 3.0.0**
  (`docs/S-102_Bathymetric_Surface_Ed_3.0.0.pdf`); Edition 2.1 files must
  still read (`S102Edition21Tests`).
- S-100 Part 8 (coverages), Part 10c (HDF5), S-102 Annex B (portrayal).

## Review checklist
1. HDF5 names match the spec exactly (case-sensitive). Values live at
   `/BathymetryCoverage/BathymetryCoverage.NN/Group_NNN/values`. Bounding
   box (`westBoundLongitude` …) and `horizontalCRS`, `verticalDatum`,
   `issueDate`, `productSpecification` are root attributes; grid
   georeferencing (`gridOriginLatitude`, `gridOriginLongitude`,
   `gridSpacingLatitudinal`, `gridSpacingLongitudinal`,
   `numPointsLatitudinal`, `numPointsLongitudinal`) is on each
   `BathymetryCoverage.NN` instance (S-100 Part 10c §10.2.1.2).
2. CRS: read `horizontalCRS`, falling back to Edition 2.1's
   `horizontalDatumValue`. Grids are often UTM (EPSG:326xx): reproject
   per pixel; never stretch a native-CRS bitmap into an EPSG:3857 bbox.
   Read leniently, write strictly: the reader takes any EPSG code, but
   Table 5-1 (§5.2) allows only 4326, WGS 84 UTM 32601–32660 / 32701–32760
   and UPS 5041 / 5042. `S102HorizontalCrs.IsAllowed` is that list, shared
   by `S102DatasetWriter` (refuses others) and `S158-100-100_0199` (reports). NAD83
   (269zz) and ETRS89 (258zz) UTM are refused with the same-zone WGS 84
   code from `Wgs84Equivalent`; relabelling skips a ~1 m datum shift, so
   it's the user's call (`s100 s102 convert --horizontal-crs`).
3. `depth` and `uncertainty` are float32 (`BathymetryValue` is an explicit
   8-byte layout); don't widen to float64 in the public API. Field order
   must match the file's compound type, not the spec table.
4. Fill value is **1,000,000f** (not NaN). Honour it via
   `S102CoverageSource.FillValue` → `CoverageMetadata.NoDataValue` →
   `CoverageColorScheme.NoDataColor` (palette `NODTA` token), so every
   renderer paints fill cells the same; `RenderNoDataFill = false` leaves
   them transparent over an ENC.
5. Grid origin is the **node** of the first grid point, not a cell edge
   (cell centres, `dataOffsetCode` 5, S-102 Ed 3.0.0 §4.4.1): bitmap
   extents need a half-cell pad, the dataset extent is
   `BathymetryCoverage.CellExtent` (origin − spacing/2 … origin +
   (n − 0.5)·spacing, §4.2.1.1.6, the writer's bounding boxes), and the
   cell under a point is `floor((p − origin)/spacing + 0.5)`
   (`PassageGrid.FindCell`), never a plain floor (#1849).
6. Row 0 is the **southernmost** row; bitmaps draw row 0 at the top, so
   flip with `rows - 1 - row`.
7. Downsampling keeps the shallowest depth (min) and largest uncertainty
   (max) per block, so shoals never fall between samples. Don't replace
   with mean or nearest.
8. Relief shading and the safety contour / coverage-limit lines are
   SoundCharts additions, not S-102 portrayal. Relief is a display aid,
   off by default (`S102Relief.LayerKey`). Water-level adjustment
   (`S102DepthAdjuster`) changes only the sampled copy, never the grid.

## Pitfalls
- GeoTIFF raster type: `PixelIsArea` (default) tie points are pixel
  corners, so the S-102 origin is half a pixel in; `PixelIsPoint` tie
  points are centres. Getting this wrong shifts the grid half a cell. Don't
  add a TIFF/GDAL NuGet dependency: the library ships into hosts such as
  the ArcGIS Pro add-in. Never take the sign from a GeoTIFF; require it.
- GeoTIFF bands are numbered from 1 (GDAL), but `GDAL_METADATA` items'
  `sample` attribute from 0. In chunky (interleaved) data, predictors 2 and
  3 difference a sample against the same sample of the previous pixel
  (stride = SamplesPerPixel), and predictor 3's byte planes span every
  sample in the row (TIFF Technical Note 3, libtiff `fpAcc`).
- A GeoTIFF uncertainty band (`--uncertainty-band`) is a magnitude in
  metres (S-102 Ed 3.0.0 §4.4.2.1, Table 10-3: lower bound 0): apply its
  own GDAL scale/offset/units, never the `--positive` sign flip. The reader
  keeps negative values as read; the writer refuses them, and the CLI
  refuses first (exit 2) naming the band. Planar bands may differ in sample
  size, so size each band's blocks separately.
- Several `BathymetryCoverage.NN` instances (tiles) may exist; iterate.
- Call `S102PortrayalCatalogue.SwitchPaletteAsync` before
  `ResolveColorScheme` (which throws until the Lua rule is loaded).
  Out-of-order contours are clamped, not thrown.
