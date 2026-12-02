#### Agent guidance

Pass the source and an explicit output path (`-o`, an `.h5` file). Three
formats are read, recognised by content, not extension: a single-resolution
BAG (an HDF5 file with `/BAG_root`), an ESRI ASCII grid (the first line is a
header key such as `ncols`) and XYZ (lines of `x y z` or `x y z
uncertainty`). A variable-resolution BAG and GeoTIFF are refused with exit
code `4`. An S-102 file as input exits `2`.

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
and `--cell-size` is refused for a BAG or an ESRI ASCII grid. A ragged or
non-numeric XYZ line, or a malformed ASCII header or value count, exits `5`
and names the line.

NAD83 and ETRS89 UTM grids are written as they are, but S-102 Edition 3.0.0
Table 5-1 lists only WGS 84, its UTM zones and UPS, so the command warns and
`s100 validate` reports `S102-R-3.1` (a warning) on the output.

For a BAG, the issue date is `--issue-date YYYYMMDD`, else the BAG metadata's
citation date (or its date stamp), else today in UTC; the summary says which.
`--bbox W,S,E,N` keeps the grid cells that overlap the box, in degrees on the
grid's own datum; for a UTM grid the box is projected and its rectangle kept.

Check the result with `s100 validate <out.h5>` and `s100 info <out.h5>`.
