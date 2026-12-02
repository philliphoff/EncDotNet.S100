#### Agent guidance

Pass the source grid and an explicit output path (`-o`, an `.h5` file). Only a
single-resolution BAG is read; the format is detected from the content (an
HDF5 file with `/BAG_root`), so the extension doesn't matter for a BAG. A
variable-resolution BAG is refused with exit code `4`, as are ESRI ASCII
grids (`.asc`), XYZ (`.xyz`) and GeoTIFF (`.tif`), which later releases may
add. An S-102 file as input exits `2`.

The command never guesses a datum or CRS. Depth is the BAG's elevation
negated. The horizontal CRS comes from the BAG metadata's reference system
(an EPSG code, a WKT `AUTHORITY`, or a geographic CRS or standard UTM zone on
WGS 84, NAD83 or ETRS89 recognised from WKT or a PROJ string). The vertical
datum comes from the names in the vertical reference system (such as
`VERT_CS["MLLW",…]`) when they name one S-102 datum. When either is missing
or unclear, the command exits `2` and names the option to add:
`--horizontal-crs <EPSG>` or `--vertical-datum <CODE>`. Ask the user for the
value rather than choosing one: a wrong datum or CRS gives a file that
validates but has wrong depths or positions. An option overrides the
metadata, and the summary says which value came from where. `--horizontal-crs`
relabels the grid; it doesn't reproject it.

The output's CRS must be one S-102 Edition 3.0.0 Table 5-1 lists: EPSG:4326,
a WGS 84 UTM zone (32601–32660, 32701–32760) or WGS 84 UPS (5041, 5042).
Another CRS exits `2` before anything is written. For a NAD83 UTM zone
(269zz), an ETRS89 UTM zone (258zz) or NAD83/ETRS89 geographic (4269, 4258),
the message names the WGS 84 code with the same zone, such as
`--horizontal-crs 32618` for EPSG:26918. That option relabels the
coordinates without a datum shift; the datums differ by about a metre, so ask
the user before passing it. The summary then has a `Relabelled:` line naming
the BAG's CRS. The command never reprojects, so a CRS with no WGS 84
counterpart (such as a state plane) can't be converted.

The issue date is `--issue-date YYYYMMDD`, else the BAG metadata's citation
date (or its date stamp), else today in UTC; the summary says which.
`--bbox W,S,E,N` keeps the grid cells that overlap the box, in degrees on the
grid's own datum; for a UTM grid the box is projected and its rectangle kept.

Check the result with `s100 validate <out.h5>` and `s100 info <out.h5>`.
