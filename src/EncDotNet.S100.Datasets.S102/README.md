# EncDotNet.S100.Datasets.S102

This package reads S-102 Bathymetric Surface datasets from HDF5 files and
portrays their depth grids with the S-102 portrayal catalogue. It also
validates a dataset against the S-102 Edition 3.0.0 checklist, writes S-102,
and converts a BAG, an ESRI ASCII grid or XYZ soundings to S-102. Reference it
when you need the depth and uncertainty grids directly. To open and render a
dataset without wiring catalogues yourself, use the
[`EncDotNet.S100`](../EncDotNet.S100/README.md) package instead.

## Install

```bash
dotnet add package EncDotNet.S100.Datasets.S102
dotnet add package EncDotNet.S100.Hdf5.PureHdf
```

`EncDotNet.S100.Hdf5.PureHdf` provides the HDF5 reader the example uses.

## Read a dataset

```csharp
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Hdf5.PureHdf;

using var file = PureHdfFile.Open("path/to/dataset.h5");
S102Dataset bathymetry = S102DatasetReader.Read(file);

BathymetryCoverage grid = bathymetry.Coverages[0];
Console.WriteLine($"EPSG:{bathymetry.HorizontalCRS}, " +
                  $"{grid.NumPointsLatitudinal} x {grid.NumPointsLongitudinal} cells");
```

`grid.Values` is row-major from the grid origin. Depths are in metres, and
cells without data hold the fill value 1,000,000. Origin and spacing are in the
dataset's horizontal CRS, which may be projected. For a full walk through the
grid, see [Reading product data](../../docs/reading-product-data.md).

## Write a dataset

`S102DatasetWriter.Encode` turns an `S102Dataset` into the S-102 Edition 3.0.0
HDF5 layout as an `Hdf5WriteGroup`. Write that with `PureHdfWriter` from
`EncDotNet.S100.Hdf5.PureHdf`:

```csharp
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Hdf5.PureHdf;

var dataset = new S102Dataset
{
    HorizontalCRS = 32619,   // WGS 84 / UTM zone 19N
    VerticalDatum = 12,      // Mean Lower Low Water
    IssueDate = "20260301",
    IssueTime = "120000Z",
    Coverages =
    [
        new BathymetryCoverage
        {
            OriginLatitude = 4_700_000,   // northing of the south-west grid point
            OriginLongitude = 300_000,    // easting of the south-west grid point
            SpacingLatitudinal = 4,
            SpacingLongitudinal = 4,
            NumPointsLatitudinal = 2,
            NumPointsLongitudinal = 3,
            Values =
            [
                new(12.5f, 0.3f), new(12.1f, 0.3f), new(S102DatasetWriter.FillValue, S102DatasetWriter.FillValue),
                new(11.8f, 0.3f), new(11.2f, 0.3f), new(10.9f, 0.3f),
            ],
        },
    ],
};

PureHdfWriter.Write(S102DatasetWriter.Encode(dataset), "102ZZ00EXAMPLE.h5");
```

The writer takes one coverage, with values row-major from the south row, depths
in metres positive down, and `S102DatasetWriter.FillValue` (1,000,000) for a
cell without data. The horizontal CRS must be one that S-102 Edition 3.0.0
§5.2, Table 5-1 lists: EPSG:4326, a WGS 84 UTM zone (EPSG:32601 to 32660 and
32701 to 32760) or WGS 84 UPS North or South (EPSG:5041, 5042).
`S102HorizontalCrs.IsAllowed` tells you whether a code is one of them. The
writer doesn't reproject. It refuses another CRS, such as a NAD83 (269zz) or
ETRS89 (258zz) UTM zone, and the message names the WGS 84 CRS with the same
zone (`S102HorizontalCrs.Wgs84Equivalent`). Labelling a NAD83 or ETRS89 grid
with that code keeps its coordinates without a datum shift, about a metre
off, so it's the data producer's decision. The vertical datum must be an
S-100 code that S-102 allows (1 to 30, or 44); the writer never assumes one.

The file declares `INT.IHO.S-102.3.0.0` and has:

- The root attributes of S-102 Table 10-2, including `verticalCS` 6498 (depth,
  metres, down) and a bounding box in degrees. For a UTM or UPS grid, the box
  is the grid's footprint projected back along its edges; a UPS grid that
  holds the pole reaches it and spans every longitude.
- `Group_F` with the `depth` and `uncertainty` rows of Table 10-3.
- `BathymetryCoverage` with the Table 10-4 attributes and `axisNames`, one
  `BathymetryCoverage.01` instance with the grid's origin, spacing, size and
  bounding box in its own CRS, and a `Group_001` with the depth and
  uncertainty ranges and the `values` compound.

Grid points are cell centres (`dataOffsetCode` 5), so both bounding boxes are
half a cell outside the outer grid points, the same footprint
`S102DatasetReader` reports as the extent (`BathymetryCoverage.CellExtent`). The writer doesn't write
`QualityOfBathymetryCoverage` or `geographicIdentifier`, which S-102 doesn't
use. `Encode` throws `ArgumentException` when the dataset can't be written:
values that don't match the grid size, a spacing that isn't positive, a
missing vertical datum or issue date, a CRS Table 5-1 doesn't list, a grid outside its
CRS's range, `NaN` or infinite values, or more than one coverage.

## Convert a BAG

`BagReader` (`EncDotNet.S100.Datasets.S102.Bag`) reads a single-resolution
BAG (Bathymetric Attributed Grid) into a `BagSurface`. `ToS102Dataset` maps
that to an `S102Dataset` for the writer:

```csharp
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S102.Bag;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Hdf5.PureHdf;

using var file = PureHdfFile.Open("path/to/survey.bag");
BagSurface surface = BagReader.Read(file);

// Give what the metadata doesn't identify; null keeps the BAG's value.
// A NAD83 or ETRS89 UTM grid needs a CRS from S-102 Table 5-1: relabelling
// it as the WGS 84 zone skips the datum shift, so decide that for your data.
int? crs = surface.HorizontalCrs;
S102Dataset dataset = surface.ToS102Dataset(new BagConversionOptions
{
    HorizontalCrs = crs is { } code && !S102HorizontalCrs.IsAllowed(code) ? S102HorizontalCrs.Wgs84Equivalent(code) : null,
    VerticalDatum = surface.VerticalDatum is null ? 12 : null,   // Mean Lower Low Water
});

PureHdfWriter.Write(S102DatasetWriter.Encode(dataset), "102US00SURVEY.h5");
```

The reader takes `/BAG_root/elevation` and `/BAG_root/uncertainty`, and the
grid size, corner points, reference systems and date from the ISO 19115 XML
in `/BAG_root/metadata`. BAG grid points are cell centres with row 0 in the
south, as in S-102, so the S-102 origin is the south-west cell centre and no
row is flipped. The spacing comes from the corner points; the reader refuses
metadata whose resolution disagrees with them.

- **`BagSurface.HorizontalCrs`** is an EPSG code from the horizontal
  reference system: a stated code, an EPSG `AUTHORITY` or `ID` in the WKT, or
  a geographic CRS or standard UTM zone on WGS 84, NAD83 or ETRS89 described
  by WKT or a PROJ string. Anything else is `null`.
- **`BagSurface.VerticalDatum`** is the S-100 code that the vertical reference
  system's names resolve to through `S102VerticalDatumNames`, such as 12 for
  `VERT_CS["MLLW",…]`. It's `null` when no name resolves, when two names
  resolve to different datums, or when the system is only an EPSG code.
- **`BagSurface.Date`** is the citation date, else the metadata's date stamp,
  as `yyyyMMdd`.

`ToS102Dataset` negates each elevation into a depth and copies the
uncertainty. A null (1,000,000) or `NaN` elevation becomes the S-102 fill
value for both, and a null uncertainty becomes the fill value. It throws
`InvalidOperationException` when the CRS, datum or date is unknown and
`BagConversionOptions` doesn't give it. `BagReader.Read` throws
`S100DatasetNotSupportedException` for a variable-resolution BAG and
`S100DatasetSchemaException` for missing or inconsistent layers or metadata.

`S102VerticalDatumNames.TryResolve` turns a code, an S-100 register label or
an abbreviation (`MLLW`, `LAT`, `MSL`, …) into a code S-102 allows. It
refuses names that don't identify one datum, such as `Chart Datum`.
`S102GridCrop.Crop` keeps the cells of a one-coverage dataset that overlap a
box in degrees; for a UTM or UPS grid it projects the box first. It doesn't
need a Table 5-1 CRS, so it also crops a NAD83 or ETRS89 UTM grid.

`s100 s102 convert` runs these steps from the command line; see the
[CLI reference](../../docs/cli.md#s102-convert).

## Convert an ESRI ASCII grid or XYZ points

The `EncDotNet.S100.Datasets.S102.Grids` namespace reads text formats into a
`SurveyGrid`: depths (positive down) on a regular grid whose origin is the
south-west cell centre, row 0 in the south. `ToS102Dataset` maps it to an
`S102Dataset`. These formats state no sign, vertical datum or date, so the
caller gives the sign as a `ZPositive` and the datum and date in
`SurveyGridConversionOptions`:

```csharp
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S102.Grids;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Hdf5.PureHdf;

// z is an elevation (positive up), so depth is -z.
SurveyGrid grid = EsriAsciiGridReader.Read("path/to/survey.asc", ZPositive.Up);

S102Dataset dataset = grid.ToS102Dataset(new SurveyGridConversionOptions
{
    HorizontalCrs = grid.HorizontalCrs ?? 32618,   // from survey.prj, if it identifies one
    VerticalDatum = 12,                            // Mean Lower Low Water
    IssueDate = "20240615",
});

PureHdfWriter.Write(S102DatasetWriter.Encode(dataset), "102US00SURVEY.h5");
```

- **`EsriAsciiGridReader`** reads the header keys `ncols`, `nrows`,
  `xllcorner` or `xllcenter`, `yllcorner` or `yllcenter`, `cellsize` (or
  `dx` and `dy`) and `NODATA_value`, in any case. It flips the north-first
  rows and moves a corner origin half a cell in. A `NODATA_value` or `NaN`
  cell has no depth.
- **`XyzReader.Scan`** reads `x y z` or `x y z uncertainty` lines, separated
  by whitespace, commas or semicolons, with `#` comments and an optional
  header line. It returns an `XyzScan` with the point count, the extent and
  the `XyzLattice` the points lie on, if any. `XyzScan.ToSurveyGrid` reads
  the file again: onto the lattice when there's no cell size or the cell size
  equals the lattice spacing, otherwise into bins.
- **`SoundingBinner`** bins soundings into square cells with a
  `SoundingStatistic`: `Shoalest` (the least depth; the default for
  navigation), `Mean` or `Deepest`. Shoalest and deepest keep the chosen
  sounding's uncertainty; mean keeps the largest in the cell. Cell centres are
  whole multiples of the cell size (`i = floor(x / size + 0.5)`), so grids
  binned with one cell size line up. Empty cells have no depth and become
  the S-102 fill value; nothing is interpolated.

The path overloads read a sidecar `.prj` file (the source's name with the
extension `.prj`) and identify its EPSG code the way `BagReader` identifies a
BAG's, including ESRI-style WKT such as `WGS_1984_UTM_Zone_18N`. When there's
no `.prj` or it isn't identified, `SurveyGrid.HorizontalCrs` is `null` and
`ToS102Dataset` needs the CRS in its options.

The points of an XYZ file lie on a lattice when each axis has at least two
distinct values, every value is within 5% of a spacing of a lattice node,
there are at least as many nodes as points but no more than ten times as
many, and no two points share a node. Lines are streamed and read twice, so
memory is proportional to the grid, not to the number of points; a grid
larger than `SurveyGrid.MaxCells` (2^28 cells) is refused. Malformed input
throws `GridFileFormatException`, with the line number when there's one.

## Convert a GeoTIFF

`GeoTiffReader` reads one band of a GeoTIFF of depths or elevations, and
optionally a band of uncertainties, into a `GeoTiffGrid`, with managed code and no TIFF or GDAL dependency. Its `Grid`
is a `SurveyGrid` laid out as above. A GeoTIFF doesn't reliably state its
sign, so the caller gives it:

```csharp
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S102.Grids;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Hdf5.PureHdf;

// The values are elevations (positive up), so depth is -z.
GeoTiffGrid tiff = GeoTiffReader.Read("path/to/survey.tif", ZPositive.Up);

// The CRS comes from the GeoKeys, and the vertical datum from
// VerticalCSTypeGeoKey when it names one S-102 datum; options override both.
S102Dataset dataset = tiff.ToS102Dataset(new SurveyGridConversionOptions
{
    VerticalDatum = tiff.VerticalDatum ?? 12,   // Mean Lower Low Water
    IssueDate = "20240615",
});

PureHdfWriter.Write(S102DatasetWriter.Encode(dataset), "102US00SURVEY.h5");
```

A file with more than one band (samples per pixel) is read one band at a
time. `GeoTiffReader.CountBands` reads only the image directory and says how
many there are; pass the band, numbered from 1 as GDAL numbers them:

```csharp
// Band 1 holds elevations; band 2, say, holds their uncertainty.
if (GeoTiffReader.CountBands("path/to/survey.tif") > 1)
{
    GeoTiffGrid elevation = GeoTiffReader.Read("path/to/survey.tif", ZPositive.Up, band: 1);
    Console.WriteLine($"Band {elevation.Band} of {elevation.BandCount}: {elevation.BandDescription}");
}
```

Without a band, a multi-band file throws `NotSupportedException`; a band
the file doesn't have throws `ArgumentOutOfRangeException`.

To fill the S-102 `uncertainty` (S-102 Ed 3.0.0 §4.4.2.1, Table 10-3:
metres, positive), name a second band. Its values go into
`SurveyGrid.Uncertainty`, and `ToS102Dataset` carries them into the
dataset:

```csharp
// Band 1 holds elevations; band 2 holds their uncertainty.
GeoTiffGrid tiff = GeoTiffReader.Read("path/to/survey.tif", ZPositive.Up, band: 1, uncertaintyBand: 2);
Console.WriteLine($"Uncertainty: band {tiff.UncertaintyBand} ({tiff.UncertaintyBandDescription}), {tiff.UncertaintySampleType}");
```

The uncertainty band has its own sample type, GDAL scale, offset and unit,
and is converted to metres as depths are, but the `ZPositive` doesn't apply
to it. NaN or `GDAL_NODATA` is `float.NaN` in the grid and the fill value
in the dataset, as is every cell without a depth. Other values are kept as
read, negative ones included: `S102DatasetWriter.Encode` refuses a negative
uncertainty (`ArgumentException`), so check them first to report them
against the band, as `s100 s102 convert` does. An uncertainty band equal to
the depth band throws `ArgumentException`. In an interleaved file both bands
come from one decoding of each strip or tile; in a planar file each band's
blocks are decoded in turn.

What the reader handles:

| Area | Read | Refused |
|---|---|---|
| Container | Classic TIFF and BigTIFF, little- and big-endian; the first image | |
| Layout | Strips or tiles; one band, or any band of an interleaved (`PlanarConfiguration` 1) or planar (2) file | A multi-band file without a band (`NotSupportedException`); interleaved samples that aren't whole bytes, or of different sizes with a predictor |
| Compression | None, LZW (5), Deflate (8, 32946), PackBits (32773) | JPEG, LERC, Zstandard, WebP and the rest |
| Predictor | 1, 2 (horizontal), 3 (floating point), across an interleaved pixel's samples as libtiff does | 3 with integer samples |
| Samples | float16, float32, float64; signed and unsigned 8-, 16- and 32-bit integers, per band (`BitsPerSample` and `SampleFormat` per sample) | Other bit depths or complex samples in the chosen band |
| Georeferencing | ModelPixelScale with one ModelTiepoint, or ModelTransformation | Rotation or shear, ground control points, a geocentric CRS |

- **Origin.** `SurveyGrid` puts the origin on the south-west pixel's
  centre (S-102 Ed 3.0.0 §4.4.1). For `GTRasterTypeGeoKey` `PixelIsArea`
  (the default) a pixel spans raster coordinates (i, j) to (i + 1, j + 1),
  so the tie point is a pixel corner and the centre is half a pixel in. For
  `PixelIsPoint` the tie point is the pixel centre. For example, 2 m pixels,
  3 rows, tie point (0, 0) → (500000, 4500000): the origin is (500001,
  4499995) for `PixelIsArea` and (500000, 4499996) for `PixelIsPoint`.
  North-first rows are flipped so row 0 is south; `GeoTiffGrid.RasterType`
  says which applied.
- **CRS.** `ProjectedCSTypeGeoKey` or `GeographicTypeGeoKey`, by
  `GTModelTypeGeoKey`, gives `SurveyGrid.HorizontalCrs`; a user-defined
  CRS (32767) gives `null`, and `HorizontalReferenceSystem` holds the keys.
- **Vertical datum.** `VerticalCSTypeGeoKey` gives
  `GeoTiffGrid.VerticalDatum` only for an EPSG tidal-datum CRS that names one
  S-102 datum, such as 5866 (MLLW depth) or 5861 (LAT depth).
  `VerticalAxis` is the CRS's direction (depth CRSs point down, height CRSs
  up), so a caller can check the sign it gave; the reader doesn't use it.
- **Values.** NaN or the `GDAL_NODATA` value (tag 42113, which applies to
  every band) has no depth. The chosen band's GDAL scale and offset in
  `GDAL_METADATA` (items whose zero-based `sample` is the band's, or with
  no `sample`) are applied, and its description is
  `GeoTiffGrid.BandDescription`. Values in feet (`VerticalUnitsGeoKey` 9002
  or 9003, or the band's GDAL unit type) are converted to metres. With no unit stated, values are taken as metres.
- **Memory.** Pixels are decoded one strip or tile at a time into the
  `float` grid, so memory is the grid plus one block. A grid larger than
  `SurveyGrid.MaxCells` is refused.

A malformed or ungeoreferenced TIFF throws `GridFileFormatException`; a
feature outside the table throws `NotSupportedException`.

## Main types

- **`S102Dataset`**: the dataset, with its horizontal CRS, vertical datum and
  bathymetry coverages.
- **`S102DatasetReader`**: reads an `S102Dataset` from an `IHdf5File`.
  - The horizontal CRS comes from the Edition 3.0.0 `horizontalCRS` root
    attribute. If that's missing, the reader uses the Edition 2.1
    `horizontalDatumValue` attribute, so both editions are georeferenced
    correctly.
  - The `verticalDatum` root attribute (S-102 Ed 3.0.0 §12.3) becomes
    `S102Dataset.VerticalDatum`, an S-100 register code. `S102CoverageSource`
    resolves it to a label through `EncDotNet.S100.DataModel.VerticalDatums`.
  - A file with more than one vertical datum has a `BathymetryCoverage.NN`
    instance for each (§10.2.5). An instance's own `verticalDatum` becomes
    `BathymetryCoverage.VerticalDatum`, and its `domainExtent.polygon`
    becomes `BathymetryCoverage.DomainExtent`. Use
    `S102Dataset.GetVerticalDatum(coverage)` for the datum that applies.
  - `ReadMetadata(file)` returns a `DatasetMetadata` with the declared product
    specification, the grid extent and `HorizontalCrsEpsg` (for UTM
    reprojection). It reads only the georeferencing attributes, not the
    `depth` and `uncertainty` values.
  - The extent is the area the cells cover. Grid points are cell centres
    (`dataOffsetCode` 5, S-102 Ed 3.0.0 §4.4.1), so it runs from
    `origin − spacing / 2` to `origin + (numPoints − 0.5) × spacing` on each
    axis: the grid envelope of §4.2.1.1.6 and the box the writer puts in the
    instance bounding box. `ReadMetadata`, `S102CoverageSource.Metadata.NativeExtent`
    and the catalog's dataset bounds all report it. It's in the dataset's
    CRS, so metres for a UTM grid.
- **`BathymetryCoverage`** and **`BathymetryValue`**: a grid and its values.
  `BathymetryCoverage.CellExtent` is the extent above for one coverage.
  `BathymetryCoverage.GroupPath` is the HDF5 path of the coverage, such as
  `/BathymetryCoverage/BathymetryCoverage.01`. Validation findings use it as
  `RelatedFeatureId`.
- **`S102DatasetWriter`** (`EncDotNet.S100.Datasets.S102.Writing`): encodes
  an `S102Dataset` as S-102 Edition 3.0.0 HDF5. See
  [Write a dataset](#write-a-dataset).
- **`S102HorizontalCrs`**: the horizontal CRSs S-102 Ed 3.0.0 Table 5-1
  allows (`IsAllowed`), the WGS 84 CRS matching a NAD83 or ETRS89 one
  (`Wgs84Equivalent`), and CRS names for messages. The writer and check
  `S158-100-100_0199` both use it.
- **`BagReader`** and **`BagSurface`** (`EncDotNet.S100.Datasets.S102.Bag`):
  read a single-resolution BAG and map it to an `S102Dataset`. See
  [Convert a BAG](#convert-a-bag).
- **`SurveyGrid`** and its readers (`EncDotNet.S100.Datasets.S102.Grids`):
  `EsriAsciiGridReader`, `XyzReader`, `SoundingBinner` and `GeoTiffReader`.
  See [Convert an ESRI ASCII grid or XYZ points](#convert-an-esri-ascii-grid-or-xyz-points)
  and [Convert a GeoTIFF](#convert-a-geotiff).
- **`LiveBathymetryGrid`** and **`LiveBathymetryRecorder`**: a tiled grid for
  live soundings, and its recording and export. See
  [Record a live survey as S-102](#record-a-live-survey-as-s-102).
- **`S102CoverageSource`**: the `ICoverageSource` for the coverage pipeline.
  See [Downsampling](#downsampling).
- **`S102PortrayalCatalogue`**: the coverage portrayal catalogue that shades
  depths. See [Portrayal](#portrayal).

The `S102DatasetProcessor` that renders, samples and validates a dataset is in
[`EncDotNet.S100.Datasets.Pipelines`](../EncDotNet.S100.Datasets.Pipelines/README.md).

## Portrayal

`S102PortrayalCatalogue` runs the bundled `BathymetryCoverage.lua` rule (S-102
Edition 3.0.0, Annex B) through an `ILuaEngine`. It resolves the colour tokens
the rule emits (`DEPDW`, `DEPMD`, `DEPMS`, `DEPVS`, `DEPIT`, `NODTA`) against
the bundled `ColorProfiles/colorProfile.xml`. The Day, Dusk and Night palettes
are all loaded, and `SwitchPaletteAsync` selects one. Call `SwitchPaletteAsync`
before `ResolveColorScheme`: it loads the Lua rule, and `ResolveColorScheme`
throws `InvalidOperationException` until it has.

The four S-102 context parameters come from `MarinerSettings`:

- `FourShades` switches between two depth bands (`DEPVS` and `DEPDW`, split
  at `SafetyContour`) and four (`DEPVS`, `DEPMS`, `DEPMD` and `DEPDW`, split at
  `ShallowContour`, `SafetyContour` and `DeepContour`).
- `SafetyContour`, `ShallowContour` and `DeepContour` are depth boundaries in
  metres.

If the contours are out of order, the catalogue clamps them to
`ShallowContour ≤ SafetyContour ≤ DeepContour` and logs a diagnostic instead
of throwing. Settings sliders can pass through out-of-order values while you
drag them, and that mustn't stop rendering.

Cells whose depth equals `S102CoverageSource.FillValue` (1,000,000) are painted
with the active palette's `NODTA` colour through
`CoverageColorScheme.NoDataColor`. Set
`S102PortrayalCatalogue.RenderNoDataFill = false` to leave them transparent.
Do this when S-102 is drawn over another layer, such as an S-101 ENC, so the
unsurveyed part of the rectangular grid doesn't hide the chart underneath.

### Safety contour and coverage limit

S-102 Edition 3.0.0 defines depth-band fills only. SoundCharts adds two lines
traced from the grid (S-98 Part A §A-6.9.1 NOTE allows OEM safety contour
functions; S-164 UserSelectedSafetyContour):

- `SafetyContourStyle(settings)` is the depth isoline at the mariner's
  `SafetyContour`, drawn as S-101 draws its safety contour: solid, 0.64 mm,
  `DEPSC`, unlabelled. It runs along the boundary between the safe and unsafe
  shades and is not adjusted for water level.
- `CoverageLimitStyle` is the border along the limit of the S-102 data, where
  S-101 depth areas and contours take over: dashed, 0.32 mm, `CHGRD`.

`S102DepthLines` in `EncDotNet.S100.Datasets.Pipelines` traces both through
the sampled grid, and `S102DatasetProcessor` returns them as two isoline
sub-layers on the `BaseChartOver` plane, next to the surface. The safety
contour stops at no-data. The limit is drawn half way between the last valid
node and the first no-data one, and not along the edges of the sampled grid.

## Downsampling

When `S102CoverageSource` draws a grid at a smaller scale, it reduces blocks of
cells to one value. Both its overview pyramid and its viewport sampling keep
the shallowest depth (minimum) and the largest uncertainty (maximum) in each
block. Every source cell belongs to a block, so a narrow shoal can't fall
between sample points. The blocks are balanced across the sampled area so the
reduced grid's georeferencing stays exact, and the pyramid stops before a
level would need a partial 2×2 block at an edge. Coverage read trace spans
report `s100.coverage.reducer=min`.

## Validation

`S102DatasetRules.ValidateFile` checks a dataset's HDF5 file and returns a
`ValidationReport`. `S102DatasetProcessor.Validate()` runs it for you. To run it
directly:

```csharp
using EncDotNet.S100.Datasets.S102.Validation;
using EncDotNet.S100.Hdf5.PureHdf;

using var file = PureHdfFile.Open(path);
var report = S102DatasetRules.ValidateFile(file);
foreach (var finding in report.Findings)
    Console.WriteLine($"{finding.RuleId} {finding.Severity}: {finding.Message}");
```

The rules are the IHO S-158:100 Edition 1.0.0 checks on S-100 Part 10c, shared
by the HDF5 products in
[`S158Part100Hdf5Rules`](../EncDotNet.S100.Core/README.md#part-10c-hdf5-checks)
and given the S-102 Edition 3.0.0 tables by `S102Hdf5Profile`. Their ids are the check
ids, such as `S158-100-100_0199`, and their severities the check classes.
Pass a `ValidationContext` with a `CrsTransformFactory`, such as
`new ProjNetCrsTransformFactory()`, to compare a projected grid's bounding box
with the file's.

A finding's `RelatedFeatureId` is the path of the HDF5 group it's about.
A file that declares an older edition gets only the checks that don't depend
on Edition 3.0.0's tables.

These checks replace earlier `S102-R-*` rules:

| Earlier rule | Check |
|---|---|
| `S102-R-1.1` (number of values) | `S158-100-100_0243` |
| `S102-R-2.1` (fill value), `S102-R-5.1` (depth range) | `S158-100-100_0189` |
| `S102-R-3.1` (horizontal CRS), `S102-R-3.2` (issue date), `S102-R-3.3` (issue time) | `S158-100-100_0199` |
| `S102-R-4.1` (grid origin) | `S158-100-100_0227` |
| `S102-R-4.2` (far corner) | `S158-100-100_0231` |

Dates and times must be in the basic ISO 8601 form (`20260902`, `105406Z`),
which is all S-100 Part 10c allows. `S102DatasetProcessor.Validate()` adds
`S102-PROJ-AXIS` for swapped coordinates, and `S102-PROJ-REOPEN` (Warning) when
the file can't be opened again to check it.

For the validation API and your own rules, see
[Custom catalogues and validation](../../docs/catalogues-and-validation.md).

## Streaming tiled bathymetry grid

For live sensor feeds such as forward-looking sonar, `LiveBathymetryGrid` in
`EncDotNet.S100.Datasets.S102.Grids` generalizes `SoundingBinner` to an
unbounded vessel track:

- Uses the same cell-snapping rule as `SoundingBinner` (`floor(x / size + 0.5)`)
  partitioned into fixed `TileSize × TileSize` spatial chunks with bounded
  memory via LRU eviction (`MaxTiles`).
- Supports `LiveBathymetryUpdateMode.Shoalest`, `Mean`, and
  `ConfidenceWeighted`, optional confidence gating (`MinConfidence`), and
  multi-ping persistence (`MinPersistenceHits`) to suppress single-ping
  water-column noise.
- Keeps a confirmed depth per cell (`DynamicCoverageCellSample.ConfirmedDepth`):
  the shoalest depth that `ConfirmationPings` separate pings (3 by default)
  read at or above. A single false echo changes `Depth` but not the confirmed
  one.
- Keeps one vertical reference per tile. When soundings arrive on another
  datum, such as when the water level drops out, the tile starts again
  instead of relabelling the depths it holds.
- Exposes thread-safe `Ingest`, fast affine `IngestLocalFrame`, point sampling
  (`TrySampleNative`), and revision-cached immutable
  `DynamicCoverageTileSnapshot` reads.

## Record a live survey as S-102

`LiveBathymetryRecorder` keeps everything a live source publishes, including
the tiles the grid evicts, and exports it as an S-102 dataset that any S-102
reader opens:

```csharp
using EncDotNet.S100.Datasets.S102.Grids;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Hdf5.PureHdf;

using var recorder = new LiveBathymetryRecorder(sonar); // any IDynamicCoverageSource

// ... pings arrive ...

var export = recorder.Export(new LiveBathymetryExportOptions { VerticalDatum = 12 }); // MLLW
PureHdfWriter.Write(S102DatasetWriter.Encode(export.Dataset), "102XX00SURVEY.h5");
Console.WriteLine($"{export.Provenance.ExportedCells} cells, {export.Provenance.OmittedCells} left out");
```

- **Vertical datum.** You have to say what the depths are measured from.
  `VerticalDatum` exports only the depths the source reduced to that datum.
  `AllowUnreducedDepths` exports the ones below the waterline instead, and
  the two are never put in one file. S-102 Ed 3.0.0 Table 10-2 has no code
  for the water surface, so an unreduced file declares `localDatum` (24).
  These depths include the tide and can't be compared with a chart.
- **Horizontal CRS.** Live grids are in Web Mercator, which S-102 doesn't
  allow (Table 5-1). The export is in the recording's WGS 84 UTM zone, or UPS
  near the poles, unless you give `HorizontalCrs`.
- **Values.** Moving cells to the export grid keeps the shoalest depth and its
  uncertainty. A cell nothing was observed in gets the fill value 1,000,000.
  A cell seen on two visits keeps the shoaler.
- **False echoes.** The export holds each cell's `Depth`, which in the
  default `Shoalest` mode includes single false echoes. Set
  `MinPersistenceHits` on the grid to keep those out.

The export is a record of what the sonar saw. It isn't a validated survey and
isn't for navigation.

## See also

- [Reading product data](../../docs/reading-product-data.md): read the depth
  grid cell by cell.
- [Render S-102 to PNG](../../docs/scenarios/render-s102-to-png.md): render a
  dataset from .NET or the command line.
- [Compose S-101 and S-102](../../docs/scenarios/compose-s101-s102.md): draw
  bathymetry under an ENC.
