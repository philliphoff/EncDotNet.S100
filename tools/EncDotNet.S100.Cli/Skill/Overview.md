Use `s100` for non-interactive inspection, validation, querying, conversion,
and portrayal of nautical datasets. Prefer machine-readable output when a
command offers it, and treat paths as local filesystem paths.

## Choosing a command

| Goal | Command |
|---|---|
| Discover supported product specifications | `s100 list-specs` |
| Discover live data sources for `--source` and their options | `s100 sources` |
| Detect a dataset's product and available time steps | `s100 info` |
| Validate a dataset, check several datasets against each other, or verify an exchange set | `s100 validate` |
| Query features or coverage values at a position | `s100 identify` |
| Check an RTZ or S-421 route against datasets (land, depths, dangers, areas, S-124 warnings, UKC) | `s100 route check` |
| Report which vessels of a fleet AIS hears, and where they are | `s100 fleet status` |
| Check what lies ahead of a fleet's vessels on their routes (areas, S-124 warnings, UKC, weather) | `s100 fleet check` |
| Find tide stations near a point | `s100 tides stations` |
| Predict the tide at a station (series, highs and lows, CSV, JSON or S-104) | `s100 tides predict` |
| Download or check the offline tide station catalogue (one file from the mirror; `--from noaa` for NOAA itself) | `s100 tides update` |
| Prepare a tide station catalogue and manifest for a mirror | `s100 tides publish` |
| Render one dataset, multiple layers, or an exchange set | `s100 render` |
| Write XYZ raster tiles (folder, PMTiles, MBTiles or GeoPackage) or one GeoTIFF for a web map or GIS | `s100 tiles export` |
| Serve a built tile set, or datasets rendered on demand, to a local web map on XYZ URLs or to a GIS as WMTS or WMS | `s100 tiles serve` |
| Convert an S-57 base cell to S-101 (or an inland ENC cell to S-401) | `s100 s57 convert` |
| Convert an S-101 dataset to an S-57 cell or exchange set for testing or S-57-only tools (not a production ENC) | `s100 s101 convert --to s57` |
| Convert gridded bathymetry (a single-resolution BAG, a GeoTIFF, an ESRI ASCII grid or XYZ points, binning scattered soundings) to an S-102 dataset | `s100 s102 convert` |
| Convert water level on a regular grid in a NetCDF-CF model file to S-104 (format 2; model output, not for navigation); a curvilinear grid or mesh is regridded linearly with `--regrid --cell-size` | `s100 s104 convert --vertical-datum <code> [--regrid --cell-size <degrees>]` |
| Convert surface currents in a NetCDF-CF model file to S-111 (a regular grid to format 2; a curvilinear grid or mesh to format 3 at its own points; knots, direction toward; model output, not for navigation) | `s100 s111 convert` |
| Convert one cell of an Esri ArcGIS Maritime S-57 NIS (a file geodatabase) to an S-57 cell or exchange set, or to S-101 (not a production ENC) | `s100 nis convert --to s57` or `--to s101` |
| Draw, tile or identify an NIS without converting it | pass the `.gdb`, or a cell path `<path>.gdb/<DSNM>`, to `tiles serve`, `render`, `identify` |
| Serve the read-only query tools to an MCP client over stdio | `s100 mcp serve` |
| Publish datasets to other machines' viewers over HTTP | `s100 feed serve` |
| Write datasets as a static feed for any web host | `s100 feed export` |
| Check a SoundCharts add-in folder the way SoundCharts does (manifest, start, handshake, health) | `s100 addin validate` |
| Read what an add-in sends for AIS, position, sonar or alerts, as JSON lines | `s100 addin probe` |
| Publish an add-in project as a folder to copy into an add-ins folder | `s100 addin pack` |

## General operating guidance

- Run `info` before `render` when the product, edition, display modes, or
  time-step indices are unknown.
- Use `--format json` for automation where supported. Diagnostics and update
  notices are written to standard error so standard output remains parseable.
- Redirected text output wraps at the console's width; when none is reported
  it uses `COLUMNS` if set to a positive number, and 80 columns otherwise.
- A dataset path may be an HDF5 coverage (`.h5`), ISO 8211 cell (`.000`), or
  GML feature dataset (`.gml`). Commands that accept exchange sets also accept
  a directory, `CATALOG.XML`, or a ZIP whose root contains `CATALOG.XML`.
- Coordinates are WGS 84 longitude/latitude unless an option explicitly says
  otherwise. `identify` takes separate latitude and longitude options;
  `render --bbox`, `tiles export --bbox` and `--center` use longitude before
  latitude.
- Every command that takes repeated `--layer` also takes `--layers-from
  <FILE>`: a UTF-8 list of dataset paths, one per line, with blank lines and
  `#` lines skipped and relative paths resolved against the list's folder. The
  listed datasets follow any `--layer` values and are treated exactly like
  them. Use it when there are more datasets than fit on the command line
  (Windows stops at 32,767 characters). A list is read once, at start.
- Data-protected (encrypted, S-100 Part 15) datasets of an S-100 exchange set
  are skipped unless a hardware ID and a permit open them: `--hardware-id-file
  <FILE>` (or `S100_HARDWARE_ID`, or `--user-permit-file` with
  `--manufacturer-key-file`), plus `--permit <PATH>` when `PERMIT.XML` and
  `PERMIT.SIGN` aren't inside the set. Permits must chain to the IHO's root or a
  `--trust-root`. Never print these files' contents or put them in arguments.
  A skipped dataset's warning says why it stayed closed. S-63 data isn't
  decrypted.
- S-101 sibling sequential updates (`.001`, `.002`, and so on) are normally
  discovered beside a base `.000` cell. Read each command's guidance because
  composite rendering deliberately handles updates differently.
- Telemetry is off unless `OTEL_EXPORTER_OTLP_ENDPOINT`, `ENC_DOTNET_OTEL_FILE`
  or `ENC_DOTNET_OTEL_CONSOLE=1` is set. Set `TRACEPARENT` to make a command's
  root span join a caller's trace. OTLP also exports the command's log, at the
  level the log options set, and the servers' HTTP request metrics. Telemetry doesn't change output or exit
  codes, except that `ENC_DOTNET_OTEL_CONSOLE` writes to standard output.
- Every command takes `--log-level`, `--verbose` and `--log-format`. Commands
  log warnings, such as skipped datasets, to standard error, and errors that end
  a command are shown at any level. The serve commands (`tiles serve`,
  `feed serve`, `mcp serve`) log from `information` to standard output, with
  warnings and errors on standard error; `mcp serve` over stdio logs only to
  standard error. Each HTTP request is one entry in the
  `S100.Http.Requests` category, with the access token masked. Set levels with
  `--log-level <LEVEL>` or `--log-level <CATEGORY>=<LEVEL>` (repeatable), or
  `S100_LOG_LEVEL` (comma-separated), and use `--log-format json` or
  `S100_LOG_FORMAT=json` to parse entries. For portrayal and Lua diagnostics,
  use `--log-level S100.Diagnostics=debug`. Client IP addresses are left out
  unless `S100.Http.ClientAddress=information` is given; they can be personal
  data, so ask before turning them on.
- A command given an option it doesn't have fails without running, and names the
  closest option on standard error.
- Do not infer that exit code `0` from `validate` means rules were available.
  Its text or JSON result distinguishes “no rules available” from a conformant
  result.

## Global flags

| Flag | Purpose |
|---|---|
| `--help` | Show progressive human-oriented help. |
| `--version` | Print the informational version. |
| `--skill` | Print this complete agent-oriented Markdown document. |

`--skill` is a top-level standalone invocation. It performs no dataset access
and no network update check.

## Exit codes

| Code | Meaning |
|---|---|
| `0` | Success. |
| `1` | Unexpected processing or I/O error; for `health`, the server didn't answer `200 OK`. |
| `2` | Invalid input, unresolved dataset, or undetected product. |
| `3` | Render output or viewport could not be produced. |
| `4` | Recognized operation or dataset capability is not supported. |
| `5` | Dataset schema is non-conforming. |
| `6` | Validation findings failed the selected validation policy. |
| `7` | `route check` or `fleet check` findings reached the `--fail-on` level. |
| `8` | `tides update --check` found newer data (from NOAA or the mirror) than the catalogue. |
| `9` | `tides publish` refused a catalogue that failed its publish check. |
| `10` | `s57 convert --strict-updates` or `s101 convert --strict-updates` found an update file that wasn't applied, or (S-57) a cancelled cell. |
| `11` | `addin validate` found an add-in with an error; `addin probe` couldn't start or reach the add-in, it failed, or nothing arrived before `--timeout`. |
