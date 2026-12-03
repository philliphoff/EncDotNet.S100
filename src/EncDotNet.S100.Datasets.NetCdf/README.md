# EncDotNet.S100.Datasets.NetCdf

`EncDotNet.S100.Datasets.NetCdf` reads NetCDF-CF wind and wave grids, such as
Copernicus Marine wave forecasts and NOAA ERDDAP `griddap` downloads, into the
shared weather grid model of
[`EncDotNet.S100.Datasets.Weather`](../EncDotNet.S100.Datasets.Weather/README.md),
and water level grids for S-104 ([Read water level](#read-water-level)).
It's managed code with no native dependencies: NetCDF-3 is read by a small
reader written from the Unidata classic format specification, and NetCDF-4 is
read through [PureHDF](https://github.com/Apollo3zehn/PureHDF).

> **Not for navigation.** Weather model data isn't official S-100 or ENC data.
> Hosts label it so wherever it appears.

The design is in [Wind and wave data](../../docs/design/weather-sources.md),
§3.2 (detection), §3.4 (the grid model) and §7.1 (this reader). To draw,
sample and pick a file, use `NetCdfDatasetProcessor` in
[`EncDotNet.S100.Datasets.Pipelines`](../EncDotNet.S100.Datasets.Pipelines/README.md#weather-grids),
which the default product registry picks up as `NetCDF`.

## Install

```bash
dotnet add package EncDotNet.S100.Datasets.NetCdf
```

## Read a file

```csharp
using EncDotNet.S100.Datasets.NetCdf;
using EncDotNet.S100.Datasets.Weather;

using var dataset = NetCdfWeatherDataset.Open("cmems_mod_glo_wav_anfc.nc");

Console.WriteLine($"{dataset.Format}: {dataset.GridSet.Origin.Model}, run {dataset.ReferenceTime:u}");
foreach (var parameter in dataset.GridSet.Parameters)
    Console.WriteLine($"{parameter.Id} ({parameter.SourceName}), {parameter.Steps.Count} steps");

// Steps are read from the file only when decoded, normalised to the
// south-west-origin grid, with missing values as NaN.
var height = dataset.GridSet.FindParameter(WeatherParameters.WaveHeight)!;
float[] values = dataset.GridSet.ReadStep(height, stepIndex: 0);
```

`NetCdfWeatherDataset` keeps the file open, because each time step is read
when it's first decoded; dispose it to close the file. `NetCdfFile` is the
format layer underneath, if you need the raw variables and attributes.

## Read water level

`NetCdfWaterLevelGrid` reads one water level (sea surface height) variable on
a regular latitude/longitude grid, or regrids one from a curvilinear grid or a
mesh when asked, apart from the weather grid model, for writing S-104 (issue
[#1845](https://github.com/philliphoff/EncDotNet.S100/issues/1845)).
`NetCdfWaterLevelConverter` in `EncDotNet.S100.Datasets.Pipelines` converts
it to an S-104 dataset, and `s100 s104 convert` calls that.

```csharp
using EncDotNet.S100.Datasets.NetCdf;

// The variable is found by standard_name, or named:
// Open(path, new NetCdfWaterLevelGridOptions { VariableName = "zeta" }).
using var grid = NetCdfWaterLevelGrid.Open("cmems_mod_glo_phy_anfc_zos.nc");

Console.WriteLine($"{grid.VariableName} ({grid.StandardName}, {grid.Units}), {grid.Times.Count} steps");
Console.WriteLine($"{grid.Grid.NumRows} x {grid.Grid.NumColumns} from {grid.Grid.OriginLatitude}, {grid.Grid.OriginLongitude}");

// Metres, row-major with the south row first, missing heights as NaN.
float[] heights = grid.ReadHeights(timeIndex: 0);
```

- **Variable.** The one named, or else the first variable on the grid whose
  `standard_name` is, in this order, `sea_surface_height_above_geoid`
  (Copernicus `zos`), `sea_surface_height_above_mean_sea_level`,
  `sea_surface_height_above_geopotential_datum`,
  `sea_surface_height_above_reference_datum`,
  `water_surface_height_above_reference_datum` or `sea_surface_height`
  (`NetCdfWaterLevelGrid.StandardNames`). Heights above the reference
  ellipsoid aren't picked automatically. Two variables with the same name fail,
  asking for one to be named.
- **Heights.** Units must be given and be a length (m, cm, mm or ft); they're
  converted to metres. Packing and missing values follow the CF rules below.
  Nothing shifts the heights: the standard name says what they're relative
  to, and the caller declares the datum.
- **Grid and time.** The same coordinate and time rules as weather grids: 1-D
  evenly spaced latitude and longitude, normalised to a south-west origin and
  −180 to 180 longitudes (`Grid` is a `GridMetadata`), and CF time in UTC.
  Uneven time steps are read as they are. `ReferenceTime` is the
  `forecast_reference_time`; `DateIssued` and `DateCreated` are the ACDD
  attributes.
- **Refused.** Projected grids, uneven spacing and a regional grid across
  the antimeridian throw `UnsupportedGridException`
  (`EncDotNet.S100.Pipelines.Coverage`), whose messages don't mention
  weather. 2-D latitude and longitude (curvilinear, such as ROMS) and
  latitude and longitude along one dimension or a UGRID `mesh`
  (unstructured, such as FVCOM and ADCIRC) throw `RegridRequiredException`
  (an `UnsupportedGridException`) unless the options ask for regridding
  (below): S-104 Edition 2.0.0 allows only data coding format 2, a regular
  grid (Table 10-1), so the model's own points can't be written. Its
  `Reason` is the message without the suggestion to regrid, for a host that
  names its own option. A variable with several levels throws
  `NotSupportedException`; length-1 dimensions are allowed.

### Regrid a curvilinear grid or a mesh

Regridding is opt-in, because the heights written are then interpolated, not
the model's (in the CLI, `s100 s104 convert --regrid --cell-size <DEGREES>`). Give a cell size in degrees, and optionally a box:

```csharp
using EncDotNet.S100.Datasets.NetCdf;
using EncDotNet.S100.Pipelines;

using var grid = NetCdfWaterLevelGrid.Open("roms_his.nc", new NetCdfWaterLevelGridOptions
{
    VariableName = "zeta",
    RegridCellSize = 0.005,
    RegridBounds = new BoundingBox(40.4, -74.1, 40.8, -73.7), // optional
});

Console.WriteLine($"{grid.Geometry}: {grid.Regridder?.CoveredNodeCount} of {grid.Grid.NumRows * grid.Grid.NumColumns} nodes inside the model");
float[] heights = grid.ReadHeights(timeIndex: 0); // interpolated onto grid.Grid
```

- **Target grid.** A regular latitude/longitude grid (EPSG:4326, as the S-104
  writer needs) whose nodes are the whole multiples of the cell size inside
  the bounding box of the model's points (land points left out), or inside
  `RegridBounds`. Each node is the sample point of the cell around it (S-104
  Ed 2.0.0 §7.9.1), so grids of one cell size line up. More than
  `LinearRegridder.MaxNodes` (4096 × 4096) nodes, no node in the box, or a
  box that misses the model throws `ArgumentException`; so does a cell size
  for a file that is already on a regular grid.
- **Interpolation** (`LinearRegridder`). Bilinear in each curvilinear cell of
  four neighbouring points (inverse bilinear, so any quadrilateral works),
  barycentric in each mesh triangle. Both give a field linear in latitude and
  longitude back exactly. No extrapolation: a node outside every cell or
  triangle is missing, and so is one whose cell or triangle has a corner
  without a position, on land (ROMS `mask_rho` 0) or, at that step, with a
  missing height (fill value, or a dry node). A node on a shared edge takes
  the first cell with no land corner.
- **Mesh connectivity.** The file's own triangles: a UGRID mesh's
  `face_node_connectivity` (water level on its nodes; 0-based unless
  `start_index`), else a variable with `cf_role` `face_node_connectivity`,
  FVCOM's `nv` (three × nele) or ADCIRC's `element` (nele × nvertex), 1-based
  unless `start_index` or a 0 index says otherwise. Faces with more than three
  nodes are split from their first node. A mesh without connectivity throws
  `UnsupportedGridException`; nothing is triangulated here. Water level on
  element centres (FVCOM `nele`) is refused, since the connectivity joins
  nodes.
- **Cost.** The target grid is the spatial index: each cell or triangle visits
  only the nodes in its bounding box, so building the weights is linear in
  the cells plus the nodes covered (about half a second for a million
  triangles), and `ReadHeights` reuses them for every step.
- **Antimeridian.** A cell or triangle spanning more than 180° of longitude
  throws `UnsupportedGridException`.

`LinearRegridder` takes plain arrays (`ForCurvilinearGrid`, `ForTriangles`,
`CreateGrid`), so it isn't tied to NetCDF.

## Read a datum offset grid

`NetCdfDatumOffsetGrid` reads a vertical datum separation surface, such as
the height of mean sea level above LAT, for the gridded datum offset of
`s100 s104 convert --datum-offset-grid` (`DatumOffsetGrid` in
`EncDotNet.S100.Datasets.Pipelines`). It reads the whole grid and closes the
file.

```csharp
var offsets = NetCdfDatumOffsetGrid.Open("msl_above_lat.nc"); // or Open(path, "variable")
Console.WriteLine($"{offsets.VariableName} ({offsets.Units}): {offsets.Grid.NumRows} x {offsets.Grid.NumColumns}");
float first = offsets.Offsets[0]; // metres, south row first, NaN where missing
```

- **Variable.** The one named, or else the only numeric variable on the
  latitude × longitude grid with length units that isn't a coordinate. None,
  or several, throws `CfConventionsException` naming the candidates.
- **Values.** Units must be given and be a length (m, cm, mm or ft); they're
  converted to metres. Packing and missing values follow the CF rules below.
  The values aren't interpreted: the caller says which datum lies above which.
- **Grid.** The same coordinate rules as water level: 1-D, evenly spaced,
  normalised to a south-west origin and −180 to 180 longitudes. Other
  dimensions (a time or a level) must have length 1, or
  `NotSupportedException` is thrown; curvilinear grids, meshes and projected
  grids throw `UnsupportedGridException`.

## Read surface currents

`NetCdfCurrentGrid` reads surface currents on a regular latitude/longitude
grid, a curvilinear grid or an unstructured mesh, for writing S-111 (issue
[#1845](https://github.com/philliphoff/EncDotNet.S100/issues/1845)).
`NetCdfCurrentConverter` in `EncDotNet.S100.Datasets.Pipelines` converts it to
an S-111 dataset, and `s100 s111 convert` calls that.

```csharp
using EncDotNet.S100.Datasets.NetCdf;

// Variables found by standard_name; name them, or give a depth, with options.
using var grid = NetCdfCurrentGrid.Open("uv.nc", new NetCdfCurrentGridOptions
{
    EastwardVariable = "water_u",
    NorthwardVariable = "water_v",
});

Console.WriteLine($"{string.Join(", ", grid.VariableNames)}: level {grid.Depth} m of {grid.LevelCount}");

// Knots and degrees true toward, missing as NaN: row-major with the south row
// first on a regular grid (Grid), or in the order of Points on a curvilinear grid or mesh.
NetCdfCurrentStep step = grid.ReadCurrents(timeIndex: 0);
Console.WriteLine(grid.Geometry == NetCdfGridGeometry.Regular
    ? $"{grid.Grid?.NumRows} × {grid.Grid?.NumColumns} grid"
    : $"{grid.Points.Count} points ({string.Join(", ", grid.CoordinateNames)})");
```

- **Variables.** The pair named in `NetCdfCurrentGridOptions`, or else the
  first pair on the grid with the standard names
  `eastward_sea_water_velocity` and `northward_sea_water_velocity`, their
  `surface_` forms, the grid-relative `sea_water_x_velocity` and
  `sea_water_y_velocity` (also `_at_u_location`/`_at_v_location`), or `sea_water_speed` with
  `sea_water_velocity_to_direction` (or `direction_of_sea_water_velocity`).
  Half a pair, or two candidates for one, fails, asking for the variables to
  be named. `Components` says which kind was read.
- **Speed.** Units must be given: m/s, cm/s, km/h or knots, converted to
  knots.
- **Direction.** Degrees clockwise from true north toward which the current
  flows, from 0 up to 360, as S-111 defines it. From velocities it's
  `atan2(u, v)`: north 0°, east 90°, south 180°, west 270°, and a calm node
  (u = v = 0) has direction 0. A direction variable must be in degrees and
  must say by its `standard_name` whether it's toward or from; a
  `sea_water_velocity_from_direction` is turned round by 180°. A node missing
  either value is NaN in both.
- **Level.** Never guessed. With one level, `Depth` (metres below the sea
  surface) comes from a length-1 vertical coordinate or a scalar coordinate
  in `coordinates`, or is 0 when both variables have `surface_` standard
  names; otherwise it's the `Depth` option, or null. A `Depth` option that
  disagrees with the file fails. With several levels along one dimension,
  the coordinate must be a z-level: a `positive` attribute (or a `depth`,
  `height` or `altitude` standard name) and units of length. The shallowest
  level is read, or the one the `Depth` option names (within 1 cm); another
  depth fails, listing the levels. Terrain-following coordinates (sigma,
  s-levels) with no level at s = 0 (see below), a level dimension with no
  coordinate, and more than one extra dimension throw
  `NotSupportedException`.
- **Positions.** Found from the variables themselves, not from the first
  latitude in the file: a UGRID `mesh` and `location` (the mesh's
  `node_coordinates`, `face_coordinates` or `edge_coordinates`), else the
  CF `coordinates` attribute, else the latitude and longitude variables on
  the variable's dimensions. `Geometry` says what they make:
  - `Regular`: 1-D latitude and longitude on their own dimensions. The same
    coordinate rules as water level; `Grid` is the `GridMetadata` and
    `Points` is empty.
  - `Curvilinear`: 2-D latitude and longitude on the variable's last two
    dimensions, as ROMS writes. `Grid` is null and `Points` lists the grid
    points read, in row-major order.
  - `Unstructured`: latitude and longitude along the variable's last
    dimension, as FVCOM and ADCIRC write, or a UGRID mesh. `Points` lists
    the nodes or element centres; FVCOM's `u` and `v` on `nele` are read at
    `lonc` and `latc`.

  Points with no valid position are left out, as are points a ROMS
  `mask_rho` of 0 marks as land. `CoordinateNames` names the latitude and
  longitude read. Nothing is interpolated.
- **Grid-relative velocity.** On a curvilinear grid, velocity with the
  standard names `sea_water_x_velocity` and `sea_water_y_velocity` is along
  the grid's axes; it's turned to east and north with the grid's `angle`
  (or a variable with standard name `angle_of_rotation_from_east_to_x`) in
  radians or degrees: east = u cos θ − v sin θ, north = u sin θ + v cos θ.
  `RotatedToEastAndNorth` says so. Velocity on a curvilinear grid with
  neither these nor eastward/northward standard names throws
  `CfConventionsException`; one along the grid with no angle throws
  `UnsupportedGridException`.
- **ROMS staggering.** When u and v are on different points, they are read
  only as a ROMS Arakawa C grid: u on (eta_rho, xi_rho − 1) and v on
  (eta_rho − 1, xi_rho) points of the rho grid of `angle`. They're averaged
  to the inner rho points, u = ½(u[j, i−1] + u[j, i]) and
  v = ½(v[j−1, i] + v[j, i]), then turned with the angle
  (`AveragedFromStaggeredPoints`). Any other pair on different points throws
  `UnsupportedGridException`; values on different points are never mixed.
- **Terrain-following levels.** CF defines s = 0 as the sea surface for
  ocean sigma and s-coordinates (CF Appendix D). ROMS `s_rho` and FVCOM
  `siglay` are layer centres whose top layer is below the surface, so they
  throw `NotSupportedException`. A coordinate with a level at s = 0 is read
  at that level as depth 0; another `Depth` fails.
- **Time.** As for water level, and the same refusals for projected grids
  and grids across the antimeridian with `UnsupportedGridException`.

## Formats

| Format | Signature | How it's read |
|---|---|---|
| NetCDF-3 classic | `CDF\x01` | Managed reader: header, fixed-size and record variables, 32-bit offsets |
| NetCDF-3 64-bit offset | `CDF\x02` | The same, with 64-bit offsets |
| NetCDF-4 | HDF5 signature | PureHDF: dimension scales, `DIMENSION_LIST`, hyperslab reads |

- **Record variables.** A `numrecs` of `0xFFFFFFFF` (a file still being
  written) is worked out from the file length.
- **Compression.** NetCDF-4 deflate and shuffle are supported (PureHDF also
  reads Fletcher-32, N-bit and scale-offset). Any other HDF5 filter, such as
  Zstandard or Blosc, fails with a `NetCdfFormatException` that names it.
- **Not supported.** CDF-5 (`CDF\x05`), NetCDF-4 groups (only the root
  group is read), and compound, enum, opaque and variable-length types. Each
  fails with a message saying so.
- **Text.** `NetCdfFile.ReadText` reads a character (`NC_CHAR`) variable as
  one string per row of its last dimension, and a string (`NC_STRING`)
  variable as one string per value. Each row of characters is decoded as
  UTF-8 and trailing NULs and white space are trimmed. NetCDF-4 stores
  `NC_CHAR` as one-byte HDF5 strings, which are reported as
  `NetCdfDataType.Char` and read as bytes, so a character that spans two of
  them survives.

## CF rules

- **Coordinates.** Latitude, longitude and time are found by `standard_name`
  (`latitude`, `longitude`, `time`), by `axis` (`Y`, `X`, `T`) or by units
  (`degrees_north`, `degrees_east`, "&lt;unit&gt; since …"). Latitude and
  longitude must be 1-D and evenly spaced; rows running south and 0 to 360
  longitudes are normalised by the weather model.
- **Time.** Units of seconds, minutes, hours or days since a reference time,
  in the `standard`, `gregorian` or `proleptic_gregorian` calendar
  (`CfTimeUnits`), rounded to the nearest millisecond. Months, years and
  other calendars fail.
- **FVCOM time.** FVCOM writes `time` as float32 modified Julian days, which
  near MJD 60000 resolve only 337.5 s, so hourly steps read from it are
  minutes off the hour and uneven. Beside it FVCOM writes `Itime` (whole
  days, in the same "days since" units), `Itime2` (`"msec since 00:00:00"`,
  milliseconds into the day) and `Times` (`"2026-10-25T00:00:00.000000"`),
  all UTC (FVCOM `src/mod_nctools.F`). Water level and currents
  (`NetCdfWaterLevelGrid`, `NetCdfCurrentGrid`) read times in this order:
  1. `Itime` + `Itime2`, when both are 1-D whole numbers along one of the
     variable's dimensions, `Itime` counts days since a date, `Itime2`
     counts milliseconds within one day, and neither holds a fill value or
     names a time zone other than UTC. They're used even when `time`
     disagrees with them.
  2. `Times`, characters along `(time, DateStrLen)` or one string per time,
     when every value is an ISO 8601 time and its `time_zone` is UTC (or
     absent). It's tried only when the file has `Itime` or `Itime2` that
     can't be read, or when the CF time coordinate is missing or its units
     can't be parsed.
  3. The CF time coordinate, as for any other file.

  Idealised FVCOM runs (`"days since 0.0"`, `time_zone = "none"`) have no
  calendar date and still fail. Weather grids read the CF time coordinate
  only.
- **Variables.** A data variable on the latitude × longitude grid is matched
  to the weather parameter table by its `standard_name` and converted to the
  table's units (feet, knots, km/h and hPa are converted, and degrees Celsius
  and Fahrenheit to kelvin; anything else makes it an unknown parameter). Extra dimensions of length 1 (a single height or
  depth) are allowed; a 10 m height is the wind level. A variable with several
  levels is listed in `IgnoredVariables` and left out.
- **Values.** `_FillValue`, `missing_value`, `valid_min`, `valid_max` and
  `valid_range` are applied to the stored values (and the NetCDF default fill
  value when there's no `_FillValue`), then `scale_factor` and `add_offset`.
- **Model and run.** The model is the first of the global `source`,
  `institution`, `creator_name` and `title` attributes that's at most 80
  characters long, so a `source` that lists input files or sensors (the HF
  radar currents name every radial file) is passed over. The run time is a `forecast_reference_time` variable or
  global attribute; without one, `ReferenceTime` is null and the grid set's
  run time is the first valid time.

Failures say what to do or what the file holds:

| Exception | When |
|---|---|
| `NetCdfFormatException` | Not NetCDF, CDF-5, a damaged or truncated file, groups only, an unsupported filter |
| `CfConventionsException` | No latitude, longitude or time coordinate; unsupported time units or calendar; no variable the parameter table knows. The message lists the variables found, with their standard names |
| `UnsupportedWeatherGridException` (an `UnsupportedGridException`) | 2-D latitude and longitude (a curvilinear grid), a `grid_mapping` variable other than `latitude_longitude` (named in the message), uneven spacing, or a regional grid across the antimeridian. A `grid_mapping` that names a variable the file doesn't have is ignored: ERDDAP subsets leave it out, and the 1-D latitude and longitude already place the grid |

## Dependencies

- `EncDotNet.S100.Datasets.Weather`: the grid model and parameter table.
- `PureHDF`: the HDF5 reader under NetCDF-4.

## See also

- [Wind and wave data — Design Note](../../docs/design/weather-sources.md)
- [NetCDF Classic Format Specification (Unidata)](https://docs.unidata.ucar.edu/netcdf-c/current/file_format_specifications.html)
- [CF Conventions](https://cfconventions.org/)
