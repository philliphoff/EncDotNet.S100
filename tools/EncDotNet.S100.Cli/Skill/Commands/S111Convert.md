#### Agent guidance

Pass a NetCDF-CF model file (NetCDF-3 or NetCDF-4) and `-o` for the S-111
file. The output is S-111 Edition 2.0.0 in data coding format 2 (regular
grid), one time step per `Group_NNN`, with `surfaceCurrentSpeed` and
`surfaceCurrentDirection` at each node.

The current is read from eastward and northward velocities (CF
`standard_name` `eastward_sea_water_velocity` and
`northward_sea_water_velocity`, or their `surface_` forms) or from a speed
(`sea_water_speed`) and a direction (`sea_water_velocity_to_direction` or
`direction_of_sea_water_velocity`). Name them with `--u-variable` and
`--v-variable`, or `--speed-variable` and `--direction-variable`, when the
file has no standard names (HYCOM's `water_u`/`water_v`, ROMS) or more than
one candidate. A direction variable named on the command line must have a
`standard_name` that says whether it points toward or from (a
`sea_water_velocity_from_direction` is turned around by 180°).

Units m/s, cm/s, km/h and knots are converted to knots, rounded to 0.01 kn.
Directions are degrees clockwise from true north toward which the current
flows (S-111 Annex A), from `atan2(u, v)`, rounded to 0.1°; a calm node
(u = v = 0) has speed 0 and direction 0. A node missing either component is
written as the S-111 fill value for both.

The level is never guessed. A file with one level is read at that level: its
depth comes from a length-1 vertical coordinate or a scalar coordinate, or is
0 m when both variables have `surface_` standard names. When the file doesn't
say, the command exits 2 and asks for `--depth` (metres below the sea
surface); give the depth the model's level stands for. A file with several
z-levels (a vertical coordinate with a `positive` attribute or a depth/height
`standard_name`, in length units) is read at the shallowest level, or at the
level `--depth` names. Terrain-following levels (sigma, s-levels) are
refused. The depth is written as `depthTypeIndex` 1 with
`surfaceCurrentDepth` negative below the sea surface (`verticalDatum` 48, sea
surface).

S-111 needs one even time step of whole seconds, at most 65,535 s. Narrow the
times with `--from`/`--to` (UTC when no offset is given) and pick every Nth
step with `--step` (a multiple of the file's step). A file with uneven steps
is refused with a message suggesting `--step`. `--bbox` keeps the nodes in a
longitude/latitude box.

`--data-dynamicity` defaults to 5 (hydrodynamic forecast); use 1 for
observations such as HF radar and 4 for a hindcast. `--issue` defaults to the
file's `forecast_reference_time`, then `date_issued` or `date_created`, then
now; the command says which it used.

Output: a summary on standard error, nothing on standard output. Exit `2` for
input it can't convert (not NetCDF, no current variables, missing or wrong
units, unknown depth, uneven times, nothing selected), `4` for unsupported
grids and levels: curvilinear (ROMS), unstructured meshes (FVCOM, ADCIRC),
projected grids, grids across the antimeridian, terrain-following levels and
variables with more than one extra dimension. Check the result with
`s100 validate <out.h5>`.

The file is model output, not an official product: its
`methodCurrentsProduct` says so and that it's not for navigation.
