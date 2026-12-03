#### Agent guidance

Pass a NetCDF-CF model file (NetCDF-3 or NetCDF-4), `-o` for the S-104 file
and `--vertical-datum`. The output is S-104 Edition 2.0.0 in data coding
format 2 (regular grid), one time step per `Group_NNN`.

`--vertical-datum` is required and is never guessed. It names the datum the
written heights are relative to. Without `--datum-offset` or
`--datum-offset-grid` it must name what
the file's heights are measured from: model output is usually relative to mean
sea level (`3` or `MSL`) or a geoid, not to a chart datum. The command then
writes the heights as the file gives them, converted to metres, so a wrong
datum gives a file that validates but reports wrong water levels. Ask the user
when the file doesn't say; the `standard_name` the command reports (for
example `sea_surface_height_above_geoid`) is a hint, not an S-100 datum.

`--datum-offset <METRES>` moves the heights to `--vertical-datum` by a
constant: the height of the file's datum above `--vertical-datum` (negative
when below), so written height = file height + offset. Mean sea level 1.2 m
above LAT: `--vertical-datum LAT --datum-offset 1.2`; below:
`--datum-offset -0.35`. Fill values, trends and uncertainty don't
change. Never invent an offset: take it from the user or a published datum
relationship for the area. A non-finite offset or one over 20 m either way
exits 2 (likely centimetres, feet or a sign mistake). The summary line and
`methodWaterLevelProduct` state the offset and convention.

`--datum-offset-grid <FILE>` takes an offset that varies over the area (a
separation grid, such as mean sea level above LAT or MLLW): NetCDF-CF, one
variable in m, cm, mm or ft on a regular latitude/longitude grid
(`--datum-offset-variable <NAME>` when several variables have length units).
Same sign convention as `--datum-offset` (height of the file's datum above
`--vertical-datum`; written = file + offset), interpolated bilinearly at each
node; 0–360 and −180–180 longitudes both work. Check the sign of a published
grid before using it: a grid of the chart datum relative to mean sea level is
the negative of this offset. Strict: a node written with a height outside the
grid, next to a missing offset, or with an offset over 20 m either way exits
2 with the count and first location; narrow with `--bbox` rather than expect
extrapolation. Fill nodes need no offset. Not with `--datum-offset` (exit
2).

The water level variable is found by CF `standard_name`
(`sea_surface_height_above_geoid`, `_above_mean_sea_level`,
`_above_geopotential_datum`, `_above_reference_datum`,
`water_surface_height_above_reference_datum`, `sea_surface_height`), or named
with `--variable` (for example a ROMS-style `zeta` without one). Units m, cm,
mm and ft are converted to metres; `scale_factor`, `add_offset`, `_FillValue`
and `missing_value` are applied, and missing heights become the S-104 fill
value.

S-104 needs one even time step of whole seconds, at most 65,535 s. Narrow the
times with `--from`/`--to` (UTC when no offset is given) and pick every Nth
step with `--step` (a multiple of the file's step). A file with uneven steps
is refused with a message suggesting `--step`. `--bbox` keeps the nodes in a
longitude/latitude box.

Trends are derived from the file's neighbouring heights against
`--trend-threshold` (m/h over 60 minutes, default 0.2). `--data-dynamicity`
defaults to 5 (hydrodynamic forecast); 4 is refused, as Edition 2.0.0 dropped
it. `--issue` defaults to the file's `forecast_reference_time`, then
`date_issued` or `date_created`, then now; the command says which it used.

S-104 Edition 2.0.0 allows only a regular grid (data coding format 2,
Table 10-1), so a curvilinear grid (ROMS) or an unstructured mesh (FVCOM,
ADCIRC, UGRID) can't be written at its own points as `s100 s111 convert`
does. Such a file is refused (exit 4) unless `--regrid --cell-size <DEGREES>`
asks for regridding (both are needed: `--regrid` without `--cell-size`, or
`--cell-size` without `--regrid`, exits 2): heights are then interpolated linearly (bilinear in grid cells,
barycentric in the file's own mesh triangles) onto grid points at whole
multiples of the cell size over the model's extent or `--bbox`, with the fill
value outside the model and wherever a cell has a land (`mask_rho`) or missing
corner. Choose a cell size near the model's spacing (for example 0.005 to
0.01 degrees for a coastal model); more than 4096 × 4096 points is refused.
Tell the user the values are interpolated; `methodWaterLevelProduct` records
it. A mesh without connectivity (`nv`, `element`, `face_node_connectivity`)
and water level on element centres are refused; `--regrid` or `--cell-size`
on a regular grid is an error (exit 2).

Output: a summary on standard error, nothing on standard output. Exit `2` for
input it can't convert (a `--datum-offset` that isn't finite or is over 20 m,
both `--datum-offset` and `--datum-offset-grid`, an offset grid that can't be
read or doesn't cover every node written,
not NetCDF, no water level variable, missing units,
uneven times, nothing selected, `--regrid` and `--cell-size` not given
together, either on a regular grid, or a cell size too small), `4` for
unsupported grids: curvilinear grids and meshes without `--regrid`, meshes without connectivity, projected grids, grids across the
antimeridian, variables with several levels, and offset grids that aren't
regular or have several times. Check the result with
`s100 validate <out.h5>`.

The file is model output, not an official product: its
`methodWaterLevelProduct` says so and that it's not for navigation.
