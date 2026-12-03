#### Agent guidance

Pass the source and an explicit output path (`-o`, an `.h5` file). Four
formats are read, recognised by content, not extension: a single-resolution
BAG (an HDF5 file with `/BAG_root`), a GeoTIFF (TIFF or BigTIFF magic
bytes), an ESRI ASCII grid (the first line is a header key such as `ncols`)
and XYZ (lines of `x y z` or `x y z uncertainty`). A variable-resolution BAG
is refused with exit code `4`. An S-102 file as input exits `2`.

The command never guesses a sign, datum or CRS. Ask the user for a missing
value rather than choosing one: a wrong sign, datum or CRS gives a file that
validates but has wrong depths or positions.

**BAG.** Depth is the BAG's elevation negated; `--positive`, `--cell-size`
and `--statistic` are refused (exit `2`). The horizontal CRS comes from the
BAG metadata's reference system (an EPSG code, a WKT `AUTHORITY`, or a
geographic CRS or standard UTM zone on WGS 84, NAD83 or ETRS89 recognised
from WKT or a PROJ string). The vertical datum comes from the names in the
vertical reference system (such as `VERT_CS["MLLW",…]`) when they name one
S-102 datum. When either is missing or unclear, the command exits `2` and
names the option to add: `--horizontal-crs <EPSG>` or `--vertical-datum
<CODE>`. An option overrides the metadata, and the summary says which value
came from where. `--horizontal-crs` relabels the grid; it doesn't reproject
it.

**ESRI ASCII grid and XYZ.** These state no sign, datum or date:

- `--positive up` (z is an elevation; depth is -z) or `--positive down` (z is
  a depth) is required; without it the command exits `2`.
- `--vertical-datum` is required (exit `2`).
- The CRS comes from a sidecar `.prj` (same name, extension `.prj`) when it
  identifies an EPSG code, else `--horizontal-crs` is required (exit `2`).
- The issue date is `--issue-date`, else today (UTC). Uncertainty is the
  fill value unless an XYZ file has a fourth column.

XYZ points that lie on a regular grid are written as that grid. Scattered
points need `--cell-size` (in the CRS's units: metres for UTM, degrees for
EPSG:4326); without it the command exits `2`. Binning uses `--statistic
shoalest` (the default: the least depth per cell, the safe choice for
navigation), `mean` or `deepest`, on depths after the sign is applied. Empty
cells are the fill value; nothing is interpolated. Cell centres are whole
multiples of the cell size. `--statistic` without `--cell-size` is refused,
and `--cell-size` is refused for a BAG, a GeoTIFF or an ESRI ASCII grid. A
ragged or non-numeric XYZ line, or a malformed ASCII header or value count,
exits `5` and names the line.

**GeoTIFF.** One band of depths or elevations, read with managed code:

- A file with more than one band (samples per pixel) needs `--band <N>`,
  numbered from 1 as GDAL numbers them (`--band 2` is `gdal_translate -b 2`).
  Without it the command exits `4` and names the band count; a band the file
  doesn't have exits `2`. Ask the user which band holds the depths or
  elevations rather than guessing: GDAL's band descriptions often say. The
  chosen band's GDAL scale, offset, unit type and description are used, and
  the summary's `Source:` line names the band. `--band` is refused (exit `2`)
  for a BAG, an ESRI ASCII grid or an XYZ file.
- `--uncertainty-band <N>` names a second band whose values become the S-102
  uncertainty, in metres (S-102 Ed 3.0.0 §4.4.2.1, Table 10-3), with that
  band's own GDAL scale, offset and units; `--positive` doesn't negate it.
  NaN or `GDAL_NODATA` is the fill value. A negative uncertainty in a cell
  to be written exits `2` before writing; so do a band out of range and the
  depth band itself. On a multi-band file `--band` is still required (exit
  `4`). Ask the user which band holds the uncertainties; band descriptions
  often say. The summary's `Uncertainty:` line names the band. Refused
  (exit `2`) for other formats.

- `--positive up` or `--positive down` is required (exit `2`); the command
  doesn't take the sign from the file. When `VerticalCSTypeGeoKey` is an
  EPSG "depth" or "height" CRS whose direction contradicts `--positive`, the
  command exits `2`.
- The horizontal CRS comes from `ProjectedCSTypeGeoKey` or
  `GeographicTypeGeoKey`, else `--horizontal-crs` is required (exit `2`).
- The vertical datum comes from `VerticalCSTypeGeoKey` only when it is an
  EPSG tidal-datum CRS that names one S-102 datum (such as 5866, MLLW depth,
  or 5861, LAT depth); otherwise `--vertical-datum` is required (exit `2`).
  The option overrides the file.
- The origin is the south-west pixel's centre: for `PixelIsArea` (the
  default) half a pixel in from the tie point's corner, for `PixelIsPoint`
  the tie point itself. The summary prints the raster type and the origin.
- A `GDAL_NODATA` value or NaN is the fill value. A GDAL scale and offset
  are applied, and values in feet (`VerticalUnitsGeoKey` 9002 or 9003) are
  converted to metres. The issue date is `--issue-date`, else today (UTC).
  Uncertainty is the fill value without `--uncertainty-band`.
- Read: strips or tiles; bands interleaved or planar; no compression, LZW,
  Deflate or PackBits; predictors 1–3; float16/32/64 and 8-, 16- or 32-bit
  integers (only the chosen band's type matters; interleaved bands must be
  whole bytes, and one size with a predictor). Exit `4` for JPEG and other
  compressions, a rotated or sheared ModelTransformation, ground control
  points or a geocentric CRS. A corrupt
  or ungeoreferenced TIFF exits `5`. `--cell-size` and `--statistic` are
  refused (exit `2`).

The output's CRS must be one S-102 Edition 3.0.0 Table 5-1 lists: EPSG:4326,
a WGS 84 UTM zone (32601–32660, 32701–32760) or WGS 84 UPS (5041, 5042).
Another CRS exits `2` before anything is written, whether it comes from the
BAG, from a GeoTIFF's GeoKeys, from an ASCII grid's or XYZ file's `.prj`, or
from `--horizontal-crs`. For a NAD83 UTM zone (269zz), an ETRS89 UTM zone
(258zz) or NAD83/ETRS89 geographic (4269, 4258), the message names the WGS 84
code with the same zone, such as `--horizontal-crs 32618` for EPSG:26918. That
option relabels the coordinates without a datum shift; the datums differ by
about a metre, so ask the user before passing it. The summary then names the
source's CRS: a `Relabelled:` line for a BAG or a GeoTIFF, or `(from the
option; the .prj file gives 26918)` for an ASCII grid or XYZ file. The command
never reprojects, so a CRS with no WGS 84 counterpart (such as a state plane)
can't be converted.

For a BAG, the issue date is `--issue-date YYYYMMDD`, else the BAG metadata's
citation date (or its date stamp), else today in UTC; the summary says which.
`--bbox W,S,E,N` keeps the grid cells that overlap the box, in degrees on the
grid's own datum; for a UTM grid the box is projected and its rectangle kept.

Check the result with `s100 validate <out.h5>` and `s100 info <out.h5>`.
