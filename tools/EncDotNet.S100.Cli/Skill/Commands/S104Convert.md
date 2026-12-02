#### Agent guidance

Pass a NetCDF-CF model file (NetCDF-3 or NetCDF-4), `-o` for the S-104 file
and `--vertical-datum`. The output is S-104 Edition 2.0.0 in data coding
format 2 (regular grid), one time step per `Group_NNN`.

`--vertical-datum` is required and is never guessed. It must name what the
file's heights are measured from: model output is usually relative to mean
sea level (`3` or `MSL`) or a geoid, not to a chart datum. The command writes
the heights as the file gives them, converted to metres, and doesn't shift
them, so a wrong datum gives a file that validates but reports wrong water
levels. Ask the user when the file doesn't say; the `standard_name` the
command reports (for example `sea_surface_height_above_geoid`) is a hint, not
an S-100 datum.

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

Output: a summary on standard error, nothing on standard output. Exit `2` for
input it can't convert (not NetCDF, no water level variable, missing units,
uneven times, nothing selected), `4` for unsupported grids: curvilinear
(ROMS), unstructured meshes (FVCOM, ADCIRC), projected grids, grids across the
antimeridian, and variables with several levels. S-104 Edition 2.0.0 allows
only a regular grid (data coding format 2, Table 10-1), so a curvilinear grid
or mesh can't be written at its own points as `s100 s111 convert` does; it
would need regridding, which the command doesn't do. Check the result with
`s100 validate <out.h5>`.

The file is model output, not an official product: its
`methodWaterLevelProduct` says so and that it's not for navigation.
