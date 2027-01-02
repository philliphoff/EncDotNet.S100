# Command-line rendering

`s100` is a cross-platform command-line tool for S-100 datasets. It renders one
dataset, or a composite of several, to a PNG, JPEG or WebP image, or to a
raster tile set for web maps, and serves those tiles to web maps and GIS
desktops. It also
validates datasets and exchange sets, reports what a dataset contains, picks
the features at a point, checks routes, converts S-57 and S-101 cells, predicts
tides and tidal currents, serves datasets to AI agents over MCP, and publishes
datasets as an S-100 feed.

`s100` uses the same portrayal and validation code as the `EncDotNet.S100`
library and SoundCharts. It renders through headless Skia renderers, so it
needs no display and suits batch scripts and CI pipelines.

## Install

Download the `s100` archive for your platform from the latest
[GitHub release](https://github.com/philliphoff/EncDotNet.S100/releases). Each
archive is self-contained: it bundles the .NET runtime and SkiaSharp's native
libraries, so you don't need to install .NET.

| Platform | Asset |
|---|---|
| Windows x64 | `s100-<version>-win-x64.zip` |
| Windows arm64 | `s100-<version>-win-arm64.zip` |
| macOS (Apple silicon) | `s100-<version>-osx-arm64.tar.gz` |
| Linux x64 | `s100-<version>-linux-x64.tar.gz` |
| Linux arm64 | `s100-<version>-linux-arm64.tar.gz` |

On macOS or Linux, extract the archive and run the tool from the extracted
folder:

```bash
tar -xzf s100-<version>-<rid>.tar.gz
./s100 list-specs
```

On Windows, extract the `.zip` and run `s100.exe list-specs`.

The macOS binary is code-signed and notarized, and Gatekeeper checks the
notarization online the first time it runs. If macOS still quarantines the
binary, for example after you copy it from another machine, clear the
attribute:

```bash
xattr -d com.apple.quarantine ./s100
```

The Windows `s100.exe` is Authenticode-signed.

### Verify a download

Every release and nightly archive has a build provenance attestation: a
signed record of the commit and workflow run that built it. To check that an
archive was built by this repository's CI and hasn't changed since, verify it
with the [GitHub CLI](https://cli.github.com/):

```bash
gh attestation verify s100-<version>-<rid>.tar.gz --repo philliphoff/EncDotNet.S100
```

The same command works for the SoundCharts archives and DMG, and for the
`.nupkg` files of the libraries. For the container image, see
[Verify the image](docker.md#verify-the-image).

On Linux, every command needs the ICU library for .NET globalization. Minimal
and container images often leave it out, and without it `s100` stops at
startup with a `Couldn't find a valid ICU package` error. On Ubuntu 24.04
install `libicu74`; on Debian 12 install `libicu72`:

```bash
sudo apt-get update
sudo apt-get install -y libicu74
```

`render` draws labels with a font built into the renderer, so fontconfig is
optional. Install `fontconfig` and a font package such as `fonts-dejavu-core`
if you want labels in a system font, or to silence the `Fontconfig error:
Cannot load default config file` warning.

#### Fonts for Chinese, Japanese and Korean text

The built-in font has no Chinese, Japanese or Korean characters, so names in
those languages are drawn as empty boxes until a font that has them is
installed. On Debian or Ubuntu:

```bash
sudo apt-get install -y fonts-noto-cjk
```

`s100` looks for fonts in `/usr/share/fonts` and its subfolders. Fonts in
`~/.local/share/fonts` or `/usr/local/share/fonts` aren't found. After you add
a font, restart `s100` and render cached tiles again. The container image comes
with a font for all three: see [Draw Chinese, Japanese and Korean names](docker.md#draw-chinese-japanese-and-korean-names).

### Nightly builds

Nightly builds of `s100` are published from `main` to the
[`nightly` prerelease](https://github.com/philliphoff/EncDotNet.S100/releases/tag/nightly)
when `main` has changed since the last one. Use them to try a fix or feature
before it's released. They're unsupported: they pass CI but get no other
testing, and they can have bugs or unfinished features.

The release's assets keep the same names, so their links always get the newest
nightly:

| Platform | Asset |
|---|---|
| Windows x64 | `s100-nightly-win-x64.zip` |
| Windows arm64 | `s100-nightly-win-arm64.zip` |
| macOS (Apple silicon) | `s100-nightly-osx-arm64.tar.gz` |
| Linux x64 | `s100-nightly-linux-x64.tar.gz` |
| Linux arm64 | `s100-nightly-linux-arm64.tar.gz` |

Install and run a nightly the same way as a release. Its version is the next
patch release plus the build date, such as `0.25.2-nightly.20261022`, and
`s100 --version` marks it as a nightly build. A nightly still shows
[update notices](#update-notices) for newer stable releases. To go back to a
stable build, install the archive from the
[latest release](https://github.com/philliphoff/EncDotNet.S100/releases/latest)
in its place.

### Docker

The `ghcr.io/philliphoff/s100` container image runs `s100` on Linux x64 and
arm64, with no other install. See [Run s100 in Docker](docker.md).

### The copy inside SoundCharts

SoundCharts ships the same `s100` executable in a `cli/` folder:

| Platform | Location |
|---|---|
| macOS | `SoundCharts.app/Contents/MacOS/cli/s100` |
| Windows | `cli/s100.exe` next to the app executable |
| Linux | `cli/s100` next to the app executable |

On macOS this copy is signed with the app, so Gatekeeper doesn't prompt for it.

### Run from source

From a clone of the repository, run the tool with the .NET SDK. Arguments
after `--` go to `s100`:

```bash
dotnet run --project tools/EncDotNet.S100.Cli -- list-specs
```

## Commands

| Command | What it does |
|---|---|
| [`render`](#render) | Renders a dataset, a composite of datasets, or a whole exchange set to an image, or writes a dataset's display list as JSON. |
| [`tiles export`](#tiles-export) | Renders a dataset, a composite of datasets, or a whole exchange set as XYZ raster tiles: a `{z}/{x}/{y}` folder, a PMTiles archive, an MBTiles database, a GeoPackage or a GeoTIFF. |
| [`tiles serve`](#tiles-serve) | Serves a built tile set or datasets on XYZ URLs and as WMTS and WMS services, for web maps and GIS desktops on this or another computer. |
| [`info`](#info) | Shows the detected product specification, edition, render support, display modes and time steps. |
| [`identify`](#identify) | Lists the features and coverage values at a latitude and longitude, including weather grids and warnings. |
| [`validate`](#validate) | Checks a dataset against its specification's rule pack, or checks an exchange set's signatures and checksums. |
| [`fleet status`](#fleet-status) | Listens to AIS and reports every vessel of a fleet, heard or not. |
| [`fleet check`](#fleet-check) | Checks what lies ahead of a fleet's vessels on their routes. |
| [`route check`](#route-check) | Checks an RTZ or S-421 route against datasets, and its under-keel clearance when it has a draft. |
| [`tides stations`](#tides-stations) | Lists tide stations near a point, from the offline station catalogue. |
| [`tides predict`](#tides-predict) | Predicts the tide at a station, as heights, highs and lows, or an S-104 dataset. |
| [`tides currents stations`](#tides-currents-stations) | Lists tidal current stations near a point, from the offline station catalogue. |
| [`tides currents predict`](#tides-currents-predict) | Predicts the tidal current at a station, as speeds and directions, slacks and maxima, or an S-111 dataset. |
| [`tides update`](#tides-update) | Downloads NOAA's tide and current stations into the offline catalogue, from the EncDotNet.S100 mirror or NOAA, or checks for newer data. |
| [`tides publish`](#tides-publish) | Prepares a tide station catalogue for a mirror: checks it, and writes it with its manifest. |
| [`list-specs`](#list-specs) | Lists the supported product specifications. |
| [`sources`](#sources) | Lists the live data sources `--source` takes, with their options and what each still needs. |
| [`health`](#health) | Checks that a `tiles serve`, `feed serve` or `mcp serve --transport http` on this computer answers, for container health checks. |
| [`s57 convert`](#s57-convert) | Converts an S-57 cell to an S-101 dataset, or an inland ENC cell to S-401. |
| [`s101 convert`](#s101-convert) | Converts an S-101 dataset to an S-57 cell or exchange set, for testing and S-57-only tools. |
| [`s102 convert`](#s102-convert) | Converts a single-resolution BAG, a GeoTIFF, an ESRI ASCII grid or XYZ points to an S-102 dataset. |
| [`nis convert`](#nis-convert) | Converts one cell of an Esri ArcGIS Maritime S-57 NIS (a file geodatabase) to an S-57 cell or exchange set, or to S-101. |
| [`s104 convert`](#s104-convert) | Converts water level on a regular grid in a NetCDF-CF model file to an S-104 dataset, or regrids a curvilinear grid or mesh first with `--regrid --cell-size`. |
| [`s111 convert`](#s111-convert) | Converts surface currents on a regular grid, curvilinear grid or unstructured mesh in a NetCDF-CF model file to an S-111 dataset. |
| [`mcp serve`](#mcp-serve) | Serves the S-100 MCP tools for a set of datasets, over standard input and output or HTTP. |
| [`feed serve`](#feed-serve) | Serves a folder, exchange set or dataset as an S-100 feed over HTTP. |
| [`feed export`](#feed-export) | Writes a folder, exchange set or dataset as a static S-100 feed. |
| [`reference export`](#reference-export) | Writes a product's chart reference as a static HTML site that works offline. |
| [`addin validate`](#addin-validate) | Checks an add-in folder as SoundCharts would: reads `addin.json`, starts the add-in and compares what it says about itself with `addin.json`. |
| [`addin probe`](#addin-probe) | Connects to an add-in, subscribes to its AIS, position, sonar, alerts or fleet data and prints what arrives as JSON. |
| [`addin pack`](#addin-pack) | Publishes an add-in project as a folder ready to copy into an add-ins folder, and optionally a zip of it. |

These options work without a command:

| Option | What it does |
|---|---|
| `--help` | Prints help. Add it after a command for that command's help, for example `s100 render --help`. |
| `--version` | Prints the tool's version. Nightly builds add `(nightly build, unsupported)`. |
| `--skill` | Prints a single Markdown document that describes every command, option, example, exit code and limitation. It's written for AI agents, has no ANSI styling, and skips the update check. |

A command doesn't run when it's given an option it doesn't have. The error, on
standard error, suggests the closest option:

```text
Error: Unknown option '--textfont-scale' for 'tiles serve'. Did you mean '--text-scale'?
```

When a file can't be read, the error starts with an
[error code](error-codes.md#files), such as `SND1004`. Search for the code to
find what causes it and how to fix it:

```text
Error: SND1004: The file is damaged or isn't in the format its name suggests. (Invalid numeric character 'U+000B' at position 0.)
```

### Update notices

Release and nightly builds check the repository's latest GitHub release at most
once every 24 hours. The latest release is always a stable one, never a nightly. When a newer version exists, each run writes one line to standard
error:

```text
Update available: s100 0.25.0 (current 0.24.0): https://github.com/philliphoff/EncDotNet.S100/releases/tag/v0.25.0
```

Standard output and the exit code don't change, so you can still parse JSON
output. Network and cache failures are silent. Development builds don't check.
To turn the check off, set the `S100_NO_UPDATE_CHECK` environment variable to
`1`, `true` or `yes`. The [container image](docker.md) sets it.

### Redirected output

When standard output is a pipe or a file, tables and text wrap at the width
the console reports. If it reports none, as .NET does on Linux for some `TERM`
values when there's no terminal, `s100` uses `COLUMNS` when it holds a positive
number, and 80 columns otherwise:

```bash
s100 info dataset.h5 > info.txt              # wraps at 80 columns
COLUMNS=120 s100 info dataset.h5 > info.txt  # wraps at 120 columns
```

A wide table can still abbreviate its column headers to fit, as it does in a
terminal of that width. Use `--format json` where a command offers it.

### Logs

Every command logs warnings, such as a dataset it leaves out, to standard
error. They don't mix with the command's result on standard output:

```text
warn: S100.Datasets[0] Skipped unsupported dataset (no known product specification, SND1008): charts/notes.gml
```

The servers, `tiles serve`, `feed serve` and `mcp serve`, also log what they do
while they run, including a line for each HTTP request:

```text
2026-12-24T15:30:21.118Z info: S100.Http.Requests[1] GET /***/12/3456/1678.png 200 14.2ms
```

The line has the method, path, status and duration. It leaves out the query,
and shows the access token in a URL as `***`. No setting puts the token in a
log entry. A request that ends because the client left before the answer has
the status `499`.

`s100` doesn't write log files. A server writes information to standard output,
and warnings and errors to standard error, so you can redirect them or let a
container platform collect them. `mcp serve` over standard input and output
logs only to standard error. If whatever reads the output stops reading, a
server drops log entries rather than wait.

Every command takes these options, which set what's logged:

| Option | Environment variable | Effect |
|---|---|---|
| `--log-level <level>` | `S100_LOG_LEVEL` | The least severe entries written: `trace`, `debug`, `information`, `warning`, `error`, `critical` or `none`. The default is `information` for a server and `warning` for the other commands. |
| `--log-level <category>=<level>` | `S100_LOG_LEVEL` | The same for one category and those below it. The most specific category applies. |
| `--verbose` | | The same as `--log-level debug`. `--debug`, on the commands that have it, does this too. |
| `--log-format <format>` | `S100_LOG_FORMAT` | `text` (the default), or `json` for one JSON object per line. |

You can repeat `--log-level`. In `S100_LOG_LEVEL`, separate the values with
commas. An option applies over its variable. An error that ends a command is
always shown, whatever the level.

| Category | Entries | Default level |
|---|---|---|
| `S100.Http.Requests` | Each request. Successful `/healthz` requests are at `debug`. | The general level |
| `S100.Http.ClientAddress` | None of its own. At `information`, each request entry includes the client's IP address. | `none` |
| `S100.Tiles` | Dataset changes and failed requests in `tiles serve`, and each block rendered at `debug`. | The general level |
| `S100.Feed` | Datasets downloaded from `feed serve`, and files it or `feed export` can't read. | The general level |
| `S100.Datasets` | Datasets left out, and those read with a reservation, such as an edition `s100` doesn't implement. | The general level |
| `S100.Convert` | The `convert` commands' reservations about their source. | The general level |
| `S100.Fleet`, `S100.Tides`, `S100.Sources` | Vessels, tide catalogue mirrors, and live sources and collections that can't be used. | The general level |
| `S100.Diagnostics` | Portrayal and Lua rule diagnostics, at `debug`. | The general level |
| `Microsoft`, `System`, `ModelContextProtocol` | The web server's and other libraries' own entries. | `warning` |

```bash
s100 render ENC_ROOT chart.png --log-level error
s100 render chart.000 chart.png --log-level S100.Diagnostics=debug
s100 tiles serve charts/ --log-level warning
s100 tiles serve charts/ --log-level S100.Http.Requests=none
S100_LOG_LEVEL=warning,S100.Http.Requests=information s100 feed serve charts/
```

#### Log client IP addresses

To see which computers use a server, turn on the client address category by
name:

```bash
s100 tiles serve charts/ --host 0.0.0.0 --log-level S100.Http.ClientAddress=information
```

Each request entry then ends with the address, such as
`client=192.168.1.105`. `--verbose` and a general level don't turn it on.

- Behind a reverse proxy, the address is the proxy's. In a container, it can be
  the container network's.
- An address identifies a connection, not a person, so the log isn't an audit
  record of who used the server.

> [!IMPORTANT]
> An IP address can be personal data, for example under the GDPR, and the paths
> show which area each client looked at and when. If you turn addresses on, you
> decide why they're collected, who can read them and how long they're kept, and
> you may have to tell the people who use the server. `s100` keeps no copy, and
> sends the log nowhere unless you turn on [log export](#telemetry); addresses
> are then exported too. Remove addresses before you attach a log to a public
> issue.

### Telemetry

`s100` can export OpenTelemetry traces, metrics and logs, for example to a collector
in a hosted sandbox. Telemetry is off unless one of these variables turns an
exporter on:

| Variable | Effect |
|---|---|
| `OTEL_EXPORTER_OTLP_ENDPOINT` | Exports traces, metrics and logs over OTLP to this endpoint. `OTEL_EXPORTER_OTLP_TRACES_ENDPOINT`, `OTEL_EXPORTER_OTLP_METRICS_ENDPOINT` or `OTEL_EXPORTER_OTLP_LOGS_ENDPOINT` turns on one signal only. The other standard `OTEL_EXPORTER_OTLP_*` variables, such as `OTEL_EXPORTER_OTLP_PROTOCOL` and `OTEL_EXPORTER_OTLP_HEADERS`, apply. |
| `ENC_DOTNET_OTEL_FILE=<path>` | Writes traces and metrics, but not logs, to `<path>` as newline-delimited JSON. |
| `ENC_DOTNET_OTEL_CONSOLE=1` | Writes traces, metrics and logs to standard output. This mixes them into the command's output, so use it only to check the setup. |

These standard variables also apply when telemetry is on:

| Variable | Effect |
|---|---|
| `OTEL_SERVICE_NAME` | The `service.name` resource attribute. Defaults to `s100`. |
| `OTEL_RESOURCE_ATTRIBUTES` | Extra resource attributes. |
| `TRACEPARENT`, `TRACESTATE` | A W3C trace context. The command's root span joins this trace, so it appears under the caller's span. |
| `OTEL_TRACES_SAMPLER` | The sampler. The default keeps the caller's sampling decision from `TRACEPARENT`. |

Each run has one root span, named `s100` and the command, for example
`s100 s57 convert`. Its tags give the command (`s100.cli.command`), its main
inputs (`s100.cli.dataset`, or `s100.cli.input`, `s100.cli.output` and
`s100.cli.target` for `s57 convert`) and the exit code (`process.exit.code`);
a non-zero exit code sets the span's status to error. The library spans for
reading, portraying and validating datasets sit under it. `s57 convert` adds
`s100.cli.s57.convert`, with `s100.cli.s57.open`, `s100.s57.translate` and
`s100.cli.s101.write` below it, and `validate` adds `s100.cli.validate`. The
`s100.cli.command.duration` histogram records each command's duration.

The exported logs are the entries of the command's [log](#logs). The same
options set what's exported: `--log-level`, `--verbose` and `S100_LOG_LEVEL`
apply to the console and the export alike, and access tokens are masked in both.

The servers also export ASP.NET Core's request metrics,
`http.server.request.duration` and `http.server.active_requests`. They have the
method, status and route of requests, such as `/{z}/{x}/{tile}`, but not the
path, the token or the client's address. HTTP requests aren't exported as
traces.

`s100` flushes telemetry before it exits, including after an error. Standard
output, standard error and the exit code are the same with telemetry on or
off, except for `ENC_DOTNET_OTEL_CONSOLE`.

```bash
OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317 \
  s100 s57 convert -o 101US00TEST.000 US5TEST.000
```

For the span names the libraries use, see [Observability](observability.md).

## render

```text
s100 render <dataset> <output> [options]
s100 render --layer <dataset> [--layer <dataset> ...] <output> [options]
s100 render <exchange-set> <output> [options]
```

`render` detects each input's product specification, runs its portrayal, and
writes an image. S-104 defines no portrayal, so S-104 is drawn with
SoundCharts' own gauges and isolines; see
[S-104 portrayal](../src/EncDotNet.S100.Datasets.S104/README.md#portrayal).
It has three forms:

- **Single dataset.** Pass a dataset file and an output path. A cell of an
  Esri ArcGIS Maritime S-57 NIS counts as one: name it
  `<path>.gdb/<DSNM>`, such as `production.gdb/US5CA98M.005` or
  `production.gdb/US5CA98M`. See [Open an NIS directly](nis-to-s57.md#open-an-nis-directly).
- **Composite.** Pass `--layer` once per dataset. The datasets are drawn into
  one image in the order the S-98 interoperability rules give them. Give the
  output path last, or with `-o`.
- **Exchange set.** Pass a folder that holds a `CATALOG.XML`, a `CATALOG.XML`
  file, or a `.zip` with one at its root. `render` composites every dataset it
  can render. `s100` recognises an exchange set given as the first argument;
  you can also name it with `--exchange-set` or `--from`.

The output format comes from the output file's extension: `.png`, `.jpg` or
`.jpeg`, `.webp`, `.pdf`, or `.json` for a [display list](#display-list-output). Any
other extension writes PNG, unless you set `--format`.

### Render options

| Option | Default | Description |
|---|---|---|
| `--layer <path>` | none | Adds a dataset as a composite layer. Repeat it for each dataset. |
| `--layers-from <file>` | none | Adds every dataset listed in a text file, as if each were given with `--layer`. See [Datasets from a list file](#datasets-from-a-list-file). |
| `--exchange-set`, `--from <path>` | none | Composites an exchange set: a folder with `CATALOG.XML`, the `CATALOG.XML` file, or a `.zip`. Can't be combined with `--layer` or `--layers-from`. |
| `--only <specs>` | all | Exchange-set form only. Composites only these product specifications, comma-separated, for example `--only S101,S128`. Hyphens and case are ignored. |
| `--permit`, `--hardware-id-file`, `--user-permit-file`, `--manufacturer-key-file`, `--trust-root` | none | Open data-protected datasets. See [Protected exchange sets](#protected-exchange-sets). |
| `-o`, `--output <path>` | positional | The output path. Use it instead of the positional output argument. |
| `--source <source>` | none | Composite and exchange-set forms only. Also draws a live data source above the datasets, such as NDBC observations or AIS targets. Repeat it for each source. A source id, optionally followed by `:` and comma-separated `name=value` options. Needs `--bbox` or `--center` and `--scale`: the source is started for that area. See [Live sources in a render](#live-sources-in-a-render). |
| `--source-timeout <seconds>` | `30` | How long to wait for each `--source`'s first data. |
| `-w`, `--width <pixels>` | `1024` | Image width. |
| `-h`, `--height <pixels>` | `768` | Image height. |
| `--format <format>` | from the extension, else `png` | `png`, `jpeg` (or `jpg`), `webp`, `pdf` or `json`. A `--format` that contradicts a recognised output extension is an error. `pdf` writes a single-page PDF (vector chart sheet with `--sheet`). `json` works in the single-dataset form only. |
| `--quality <1-100>` | `90` | Encoder quality for `jpeg` and `webp`. Ignored for `png`. |
| `--palette <palette>` | `day` | `day`, `dusk` or `night`. |
| `--chart-theme <theme>` | `ecdis` | S-101 / S-57 portrayal theme: `ecdis` (default IHO S-101 / S-52) or `paper` (`paper-chart`, IHO S-4 / INT 1 paper-chart overlay). |
| `--sheet` | off | Renders a traditional nautical paper-chart surround: graduated lat/lon neatline border with DMS labels, dual-ring magenta compass rose, linear scale bar (NM and m/km), and framed title/metadata block. Rejected with `--format json`. |
| `--title <text>` | from dataset | Chart title printed in the `--sheet` title block. |
| `--magnetic-variation <degrees>` | from dataset | Magnetic variation in degrees (east positive, west negative) for the `--sheet` compass rose. Defaults to the dataset's `MagneticVariation` feature when present. |
| `--dpi <dpi>` | `150` | Target print resolution in DPI for `--sheet` natural scale calculation and PDF page sizing (1–2400). |
| `--no-compass-rose` | off | Omits the compass rose from a `--sheet` render. |
| `--no-scale-bar` | off | Omits the linear scale bar from a `--sheet` render. |
| `--no-title-block` | off | Omits the title and metadata block from a `--sheet` render. |
| `--national-language <code>` | the catalogue's, `eng` | ISO 639-2 language, such as `fra`, to prefer for chart text where the product's portrayal supports it (S-101, S-131). A bibliographic code such as `fre` is read as its terminology code. A feature with no name in that language shows its default name. |
| `--symbol-scale <factor>` | `1.0` | Multiplies the size of point symbols, soundings included. Must be greater than 0. |
| `--text-scale <factor>` | `1.0` | Multiplies the size of text labels. Must be greater than 0. |
| `--time-step <index>` | `0` | Zero-based time step for time-series datasets (S-104, S-111, GRIB2, NetCDF, CAP). `s100 info` lists the steps. |
| `--background <hex>` | opaque white | Background colour, `#RRGGBB` or `#AARRGGBB`. |
| `--bbox <minLon,minLat,maxLon,maxLat>` | fit to the data | Draws this WGS-84 bounding box. Can't be combined with `--center` and `--scale`. |
| `--center <lon,lat>` | fit to the data | Centre of the view. Use with `--scale`. |
| `--scale <denominator>` | fit to the data | Scale denominator, for example `50000` for 1:50,000. Use with `--center`. |
| `--no-text` | off | Hides text. Same as `--hide text`. |
| `--hide <categories>` | none | Hides drawing-instruction categories, comma-separated: `text`, `points`, `lines`, `areas`. Adds to `--no-text`. |
| `--basemap <mode>` | `none` | `offline` draws the bundled Natural Earth 1:10m land layer under the chart, in a parchment tone (`238,232,220`). Online tile basemaps aren't available. |
| `--display-mode <mode>` | `ice-concentration` | S-411 only. `ice-concentration`, `ice-sod` (stage of development), or `ice-navigational`. See [Sea-ice display modes](#sea-ice-display-modes). |
| `--show-layer <keys>` | none | Single-dataset form only. Draws sub-layers that are off by default, comma-separated by key, as the SoundCharts Display controls switches do: for example `weather.precipitation,weather.cape,weather.cloud`. `s100 info` lists a dataset's layer keys. |
| `--no-updates` | off | Single-dataset form only. Renders an S-101 base cell without its update files. See [S-101 updates](#s-101-updates). |
| `--lua-engine <engine>` | `luacsharp` | The Lua engine that runs the portrayal rules: `luacsharp` or `moonsharp`. See [Lua engine](#lua-engine). |
| `--catalogue-version <version>` | `latest` | Which bundled catalogue edition draws S-101 charts: `latest`, `match` or a bundled version such as `2.0.0`. See [Catalogue version](#catalogue-version). |
| `--debug` | off | Prints full stack traces on error, and [logs](#logs) at `debug`, including portrayal and Lua diagnostics. |

`--hide`, `--no-text` and `--basemap` apply to every layer of a composite.

### Live sources in a render

`--source` draws a live data source over a composite, as SoundCharts draws a
live feed over the chart. Each source is started for the `--bbox` or
`--center` and `--scale` area and given `--source-timeout` for its first data.
A source with nothing by then, or whose range is narrower than the area, is
left out with a warning on standard error, and the image is written without
it. An unknown source or option exits with code `2`. A source that needs a key
reads it from its environment variable, never from `--source`.
[`sources`](#sources) lists them.

```bash
s100 render --layer chart.000 -o buoys.png --bbox -70.9,42.2,-70.5,42.5 --source ndbc.realtime
```

### Render examples

```bash
s100 render currents.h5 currents.png --time-step 6 --palette night
s100 render enc.000 paper.png --chart-theme paper
s100 render enc.000 sheet.png --chart-theme paper --sheet --width 1600 --height 1200
s100 render enc.000 sheet.pdf --chart-theme paper --sheet --dpi 300 --title "Seattle Approaches" --magnetic-variation 15.2
s100 render warnings.gml warnings.png --width 2048 --height 1536
s100 render warnings.gml warnings.jpg --quality 85
s100 render warnings.gml preview.webp
s100 render seaice.gml seaice.png --no-text
s100 render seaice.gml seaice.png --basemap offline
s100 render chart.gml chart.png --hide text,points
s100 render enc.000 window.png --bbox -1.5,50.0,-1.0,50.5
s100 render enc.000 window.png --center -1.25,50.25 --scale 50000
s100 render bathy.h5 window.png --bbox -1.5,50.0,-1.0,50.5
```

Composite several datasets:

```bash
s100 render --layer enc.000 --layer bathy.h5 --layer warnings.gml chart.png
s100 render --layer enc.000 --layer bathy.h5 -o chart.png --bbox -1.5,50.0,-1.0,50.5
s100 render --layer enc.000 --layer warnings.gml chart.png --basemap offline
```

Composite an exchange set:

```bash
s100 render exchange-set/ chart.png
s100 render exchange-set/CATALOG.XML chart.png
s100 render --exchange-set exchange-set.zip -o chart.png
s100 render --from exchange-set/ chart.png --only S101,S102
```

### Viewport

Without `--bbox` or `--center` and `--scale`, `render` fits the image to the
dataset's extent, or to the combined extent of every layer. The fit handles
the antimeridian: data that crosses ±180°, such as an S-411 product spanning
175°E to 225°E, is framed on its own narrow extent instead of the whole world.

With an explicit viewport:

- A single vector dataset also applies scale visibility (S-100 Part 9), so
  features outside their display-scale range are hidden.
- Gridded S-102, S-104 and S-111 coverages sample only the cells inside the
  viewport. For a projected grid, the window is transformed into the grid's
  own CRS, and the sampled cells are reprojected for output.
- Station and node datasets (S-104, S-111) draw their glyphs in the viewport.
- Any part of the image outside the data shows the background or basemap.

### Datasets from a list file

Windows stops a command line at 32,767 characters, which a few hundred
`--layer` options with long paths can pass. `--layers-from <file>` reads the
datasets from a file instead. `render`, `tiles export`, `tiles serve`,
`identify` and `mcp serve` all take it.

- The file is UTF-8 text with one dataset path per line.
- Blank lines and lines starting with `#` are skipped, and spaces around a
  path are trimmed.
- A relative path is read from the list file's folder, not the current
  folder.
- The listed datasets come after any `--layer` options, in file order, and are
  checked and drawn the same way. You can give `--layers-from` more than once.
- A list that's missing or names no datasets is an error.
- The list is read once, when the command starts.

```text
# charts.txt
US5MA1AM/US5MA1AM.000
US5MA1BO/US5MA1BO.000
bathy/102US00_BOSTON.h5
```

```bash
s100 tiles serve --layers-from charts.txt
```

### Compositing multiple datasets

- **Layer order.** The S-98 interoperability rules order layers by display
  plane. The order of your `--layer` options only breaks ties within a plane,
  so it usually has no visible effect. For example, an S-102 surface already
  draws above an S-101 chart.
- **Overlapping cells.** Where a finer chart cell's data coverage overlaps a
  coarser cell, the coarser cell is hidden there, as in SoundCharts. A cell's
  data coverage is the union of its coverage areas, and a finer cell takes part
  only where its coverage meets the coarser cell's, not just its bounding box.
  Cells are ranked by compilation scale, or by minimum display scale when a
  cell has none. Between cells of the same minimum display scale, the one with
  the finer maximum display scale ranks finer. Cells of the same rank don't hide
  each other.
- **No S-101 updates.** The composite and exchange-set forms don't apply S-101
  update files. To render a cell with its updates, render it on its own.
- **Skipped datasets.** In an exchange set, datasets with an unsupported
  product specification or a missing file are skipped with a warning on standard
  error. So are data-protected (encrypted) datasets, unless you pass
  [a permit and hardware ID](#protected-exchange-sets) that open them. Update files, and updates whose
  base cell isn't in the set, are skipped too. If nothing renderable is left,
  `render` exits with code `2`.
- **ZIP archives.** A `.zip` exchange set is read in place. Nothing is extracted
  to disk, but each dataset is unpacked in memory while it's open.

### S-101 updates

When the single-dataset form renders an S-101 base cell (`.000`), it finds the
update files (`.001`, `.002`, and so on) in the same folder and applies them in
order first (S-100 Part 10a). `info` and `validate` do the same. A missing,
out-of-order or unreadable update is reported but doesn't stop the command. Pass
`--no-updates` to use the base cell as it is.

### Sea-ice display modes

An S-411 dataset carries the full WMO egg code, so the same data can be drawn
in any of its display modes:

- `ice-concentration`: total concentration. This is the default.
- `ice-sod`: stage of development.
- `ice-navigational`: a provisional preview derived from total concentration.
  It isn't a POLARIS or RIO navigational-risk calculation.

In a composite, every S-411 layer uses the mode. Passing `--display-mode` for a
dataset that isn't S-411 is an error. `s100 info` lists the modes a dataset
supports.

### Display-list output

With a `.json` output path or `--format json`, the single-dataset form writes
what the renderer draws as data instead of an image: every line, area, pattern
fill, symbol and text label, with its full geometry, resolved colours and sizes,
and the anchor it's placed at. A renderer in another process (an ArcGIS Pro or
QGIS symbology exporter, a vector PDF or SVG writer) can draw the chart from it
the way the viewer does. It's also handy to review, diff or snapshot-test a
portrayal change as text.

```bash
s100 render 101AA00DS0008.000 chart.json
s100 render warnings.gml out.txt --format json
```

The entries come from the same scene the image is drawn from, so they already
have the portrayal's decisions applied:

- A line shared by several features (adjoining areas, or a line feature on an
  area's edge) is given once, by the line drawn last, so a shared dashed edge
  isn't drawn as overlapping copies that look solid (S-100 Part 9 line
  suppression).
- A multi-part curve or surface gives one entry per part.
- A pattern fill's rings are only the part left visible after higher-priority
  patterns and opaque fills are cut away.
- Point symbols and text carry the anchor the viewer uses: the centroid or an
  interior point of a surface, the position along a curve, and so on.
- Colours are resolved for the palette, and sizes are in display pixels.

Vector products (S-101, S-57 and the GML products) have display lists. Coverage
products (S-102, S-104, S-111) don't, and `render` exits with code `3`.
`--palette`, `--national-language`, `--symbol-scale`, `--text-scale`,
`--display-mode`, `--time-step`, `--hide` and `--show-layer` change the output
as they change the image. `--width`, `--height`, `--quality` and `--background`
are ignored. `--bbox`, `--center` and `--scale` are errors, because the output
has no viewport. The output has no timings, so two runs over the same dataset
and options produce identical files.

#### The document

```json
{
  "schemaVersion": 2,
  "dataset": "101AA00DS0008.000",
  "product": "S-101",
  "spec": "S-101/0.0.0",
  "palette": "day",
  "symbolScale": 1,
  "textScale": 1,
  "crs": "EPSG:4326",
  "sizeProfile": {
    "svgPixelsPerMillimetre": 3.7795,
    "pointSymbolScale": 0.6,
    "millimetresPerPixel": 0.32,
    "patternPixelsPerMillimetre": 1.5,
    "pixelsPerFontPoint": 1
  },
  "subLayerCount": 2,
  "instructionCount": 517,
  "opCount": 517,
  "categoryCounts": { "areas": 43, "patterns": 17, "lines": 140, "points": 56, "text": 261 },
  "subLayers": [
    { "index": 0, "key": "s101.areas", "name": "S-101 (areas): 101AA00DS0008.000", "plane": "BaseChartUnder", "instructionCount": 60 }
  ],
  "ops": [
    {
      "kind": "line",
      "order": 118,
      "subLayer": 1,
      "feature": "42",
      "plane": "UnderRadar",
      "viewingGroups": [12410],
      "drawingPriority": 15,
      "coordinates": [[62.7584818, -32.4908714], [62.7724818, -32.4828714]],
      "lineStyle": "PILPNT01",
      "stroke": true,
      "widthPx": 1,
      "dashArrayPx": [18.75, 18.75],
      "symbolIntervalPx": 37.5,
      "lineSymbols": [{ "symbol": "PILPNT02", "positionPx": 28.125, "rotation": 0, "scale": 0.8268, "pivot": [0, 0] }],
      "color": "#4C5B63FF",
      "colorToken": "CSTLN"
    },
    {
      "kind": "text",
      "order": 209,
      "subLayer": 1,
      "feature": "25",
      "plane": "UnderRadar",
      "viewingGroups": [33020, 90031],
      "drawingPriority": 15,
      "anchor": [62.7230744, -32.4746663],
      "placement": { "kind": "Line", "part": 0, "linePosition": 0.5, "segment": 1, "segmentPosition": 0.5 },
      "text": "3",
      "fontSizePx": 10,
      "fontWeight": "Medium",
      "fontProportion": "Proportional",
      "fontSlant": "Upright",
      "horizontalAlignment": "Center",
      "verticalAlignment": "Center",
      "color": "#768C97FF",
      "colorToken": "DEPCN"
    }
  ]
}
```

`schemaVersion` changes when a field is removed or changes meaning. New fields
can appear without a change, so ignore fields you don't know. Fields with no
value are left out.

The top level:

| Field | Meaning |
|---|---|
| `crs` | Always `EPSG:4326`: positions are `[longitude, latitude]` in degrees, as in GeoJSON, to 7 decimal places. Near the antimeridian a line or ring can run past ±180° so it stays continuous. |
| `sizeProfile` | How S-100 Part 9 sizes were turned into display pixels. `millimetresPerPixel` converts any `…Px` value back to millimetres. |
| `instructionCount` | Drawing instructions in the portrayal's display list. |
| `opCount` | Entries in `ops`. An instruction can give several (one per edge or part) or none (no geometry, or every edge drawn by another line). |
| `subLayers` | The portrayal's sub-layers, drawn in this order. |
| `ops` | What's drawn, in draw order. |

Every entry in `ops` has:

| Field | Meaning |
|---|---|
| `kind` | `area`, `pattern`, `line`, `point` or `text`. |
| `order` | Position in the draw order, from 0. Draw entries in this order. |
| `subLayer` | Index into `subLayers`. |
| `feature` | The dataset feature it portrays. |
| `plane` | `UnderRadar` or `OverRadar`. |
| `viewingGroups` | The viewing groups it belongs to. It's hidden if any of them is turned off. |
| `drawingPriority` | Its S-100 Part 9 drawing priority. |
| `scaleMinimum`, `scaleMaximum` | The scale denominators it's drawn between (SCAMIN, SCAMAX). Draw it when `scaleMaximum` ≤ the display's scale denominator ≤ `scaleMinimum`; a missing one is no limit. |

By kind:

| Kind | Fields |
|---|---|
| `area` | `rings`: the outer ring then any holes, each a list of positions. `fill` (`#RRGGBBAA`, with transparency applied), `fillToken` (the palette colour name), `transparency`, and `outline` (`color`, `widthPx`) when there is one. |
| `pattern` | `rings` and `areaFill`, the catalogue area-fill name. The rings are the part left visible after clipping. |
| `line` | `coordinates`; `lineStyle`, the catalogue line style or `_simple_`; `stroke`, `false` when the style only places symbols; `color`, `colorToken`, `widthPx`; `dashArrayPx`, alternating on and off lengths, with `dashPhasePx` where the first dash starts; `defaultDash` when the line is dashed with no dash lengths given; and `lineSymbols` repeated every `symbolIntervalPx`, each with its `symbol` name, `positionPx` within the interval, `rotation` relative to the line's direction, `scale` and `pivot`. |
| `point` | `anchor`, `placement`, `symbol` (the catalogue symbol name), `scale` (multiply the symbol's SVG size at `svgPixelsPerMillimetre` by this), `pivot` (the symbol's pivot as a fraction of its width and height from the centre), `rotation` in degrees clockwise with `rotationCrs` (`Portrayal` keeps the angle on screen, `Geographic` turns with the chart), and `offsetPx`. A symbol that couldn't be found has `fallbackColor` instead, drawn as a dot. |
| `text` | `anchor`, `placement`, `text`, `font` (the font reference, when given), `fontSizePx`, `fontWeight`, `fontProportion`, `fontSlant`, `color`, `colorToken`, `background`, `halo` (`color`, `widthPx`), `horizontalAlignment`, `verticalAlignment`, `offsetPx` and the portrayal's `rotation`, which the viewer doesn't apply. |

`offsetPx` is `[x, y]` in display pixels from the anchor, with `y` as the
renderer applies it on screen.

`placement` says how a point symbol's or text's anchor was chosen:

| Field | Meaning |
|---|---|
| `kind` | `Point` (the feature's point, or the first vertex), `Coordinate` (a position given by the portrayal, such as each sounding), `Line` (a fraction along a curve), `Surface` (inside a surface), `CurveMiddleVertex` or `RingVertexMean`. |
| `part` | The part of a multi-part feature it's on. |
| `linePosition` | For `Line`, the fraction along the curve, from 0 to 1. |
| `segment`, `segmentPosition` | For `Line`, the vertex that starts the segment the anchor is on and how far along that segment, in the feature's own latitude and longitude. For `CurveMiddleVertex`, `segment` is the vertex. |
| `visibleParts` | `true` when the viewer moves the anchor into the part of the surface in view as you pan. `anchor` is where it goes with the whole surface in view. |

## tiles export

```text
s100 tiles export <dataset> -o <output> [options]
s100 tiles export --layer <dataset> [--layer <dataset> ...] -o <output> [options]
s100 tiles export <exchange-set> -o <output> [options]
s100 tiles export <folder> -o <output> [options]
```

`tiles export` renders datasets as raster tiles on the XYZ Web Mercator grid
that MapLibre, Leaflet and OpenLayers use. The tiles carry the S-100 portrayal
itself (symbols, scale minimums and palettes), so a web map shows the chart
without styling it. It takes the same three input forms as
[`render`](#render), and `-o` is required. It also takes a folder of datasets:

- **Folder.** Pass any other folder, and every dataset in it and its
  subfolders is tiled, as [`mcp serve`](#mcp-serve) finds them. An S-100
  exchange set inside it is read through its `CATALOG.XML`. An S-57 exchange
  set (an `ENC_ROOT` folder holding a `CATALOG.031`) is read as a folder of
  cells, whether you pass it, its `CATALOG.031`, or a folder above it, or name
  it with `--from`. An Esri ArcGIS Maritime S-57 NIS file geodatabase (a
  `.gdb` folder) is read as one S-57 dataset per cell; see
  [Open an NIS directly](nis-to-s57.md#open-an-nis-directly). Loose S-101 cells get their update files, as a single cell
  does, but cells in an S-100 exchange set don't. The GRIB2 files in one
  folder are one model run, and one storm's NHC advisory zips are one
  advisory; a folder holding both is tiled as both. Any other `.zip` in a
  folder is skipped with a warning: open it on its own. A dataset that can't
  be opened or tiled is skipped with a warning.

The container comes from the output path:

- **Folder.** Tiles are written as `<output>/{z}/{x}/{y}.png` (or `.jpg`,
  `.webp`), with a `tiles.json` [TileJSON](https://github.com/mapbox/tilejson-spec)
  file whose tile URL is relative to the folder.
- **PMTiles.** An output ending in `.pmtiles` is written as one
  [PMTiles](https://docs.protomaps.com/pmtiles/) version 3 archive, which a
  static web host can serve. Identical tiles are stored once. The archive's
  metadata holds the same TileJSON fields.
- **MBTiles.** An output ending in `.mbtiles` is written as one
  [MBTiles](https://github.com/mapbox/mbtiles-spec) 1.3 SQLite database, the
  format many tile servers read. Rows are numbered from the south, as MBTiles
  requires. The `metadata` table holds the standard keys plus `tileSize` and
  the display settings, prefixed `s100:`.
- **GeoPackage.** An output ending in `.gpkg` is written as one
  [OGC GeoPackage](https://www.geopackage.org/) 1.4 tile pyramid, which
  QGIS, ArcGIS Pro, GDAL and field apps such as QField open as an offline
  raster layer. The tiles are in a table named `chart`, in EPSG:3857 on the
  Web Mercator grid, so each zoom level is a tile matrix, and rows are
  numbered from the north as in XYZ. The TileJSON is kept as GeoPackage
  metadata. WebP tiles register the `gpkg_webp` extension, which not every
  reader supports, so use PNG or JPEG for the widest reach.
- **GeoTIFF.** An output ending in `.tif` or `.tiff` is written as one
  [Cloud-Optimized GeoTIFF](https://cogeo.org/) in EPSG:3857, for tools that
  take a single georeferenced image. The maximum zoom is the full-resolution
  image and each lower zoom is an overview, down to an image a tile or two
  across, so `--min-zoom` only limits how far the overviews go. The image is
  whole tiles of its smallest overview, so it can reach past the data; tiles
  with nothing on them are left out of the file, and read as transparent.
  PNG and WebP tiles are stored as RGBA with Deflate compression, and JPEG
  tiles as they are (no transparency, and empty areas read as black). The
  file is a BigTIFF when it would pass 4 GB. It can't cross the antimeridian.

Set `--container` to choose the container whatever the extension. An existing
`.pmtiles`, `.mbtiles`, `.gpkg` or `.tif` file at the output path is replaced only once the new
one is finished: the new file is written beside it, with `.partial` added to
its name, and then moved into its place. Until then a [`tiles serve`](#tiles-serve)
reading the old file keeps serving it, and if the export fails or is stopped,
the old file is left as it was.

### Tiles export options

| Option | Default | Description |
|---|---|---|
| `--layer <path>` | none | Adds a dataset as a composite layer. Repeat it for each dataset. |
| `--layers-from <file>` | none | Adds every dataset listed in a text file, as if each were given with `--layer`. See [Datasets from a list file](#datasets-from-a-list-file). |
| `--exchange-set`, `--from <path>` | none | Tiles an exchange set: a folder with `CATALOG.XML`, the `CATALOG.XML` file, or a `.zip`. Can't be combined with `--layer` or `--layers-from`. |
| `--only <specs>` | all | Exchange-set and folder forms only. Tiles only these product specifications, comma-separated. |
| `--permit`, `--hardware-id-file`, `--user-permit-file`, `--manufacturer-key-file`, `--trust-root` | none | Open data-protected datasets. See [Protected exchange sets](#protected-exchange-sets). |
| `-o`, `--output <path>` | required | A folder, a `.pmtiles` file, a `.mbtiles` file, a `.gpkg` file or a `.tif` file. Its parent folder must exist. |
| `--container <kind>` | from the output | `xyz` (a folder), `pmtiles`, `mbtiles`, `gpkg` or `geotiff`. |
| `--min-zoom <0-24>` | from the data | Lowest zoom level. See [Zoom levels](#zoom-levels). |
| `--max-zoom <0-24>` | from the data | Highest zoom level. |
| `--bbox <minLon,minLat,maxLon,maxLat>` | the data's extent | Writes only the tiles that cover this WGS-84 bounding box. Datasets that can't draw in those tiles aren't portrayed. See [Zoom levels](#zoom-levels). |
| `--tile-size <pixels>` | `256` | `256`, or `512` for high-DPI tiles of the same grid. |
| `--format <format>` | `png` | `png`, `jpeg` (or `jpg`) or `webp`. |
| `--quality <1-100>` | `90` | Encoder quality for `jpeg` and `webp`. Ignored for `png`. |
| `--palette <palette>` | `day` | `day`, `dusk` or `night`. |
| `--chart-theme <theme>` | `ecdis` | S-101 / S-57 portrayal theme: `ecdis` (default IHO S-101 / S-52) or `paper` (`paper-chart`, IHO S-4 / INT 1 paper-chart overlay). |
| `--sheet` | off | Renders a traditional nautical paper-chart surround: graduated lat/lon neatline border with DMS labels, dual-ring magenta compass rose, linear scale bar (NM and m/km), and framed title/metadata block. Rejected with `--format json`. |
| `--title <text>` | from dataset | Chart title printed in the `--sheet` title block. |
| `--magnetic-variation <degrees>` | from dataset | Magnetic variation in degrees (east positive, west negative) for the `--sheet` compass rose. Defaults to the dataset's `MagneticVariation` feature when present. |
| `--dpi <dpi>` | `150` | Target print resolution in DPI for `--sheet` natural scale calculation and PDF page sizing (1–2400). |
| `--no-compass-rose` | off | Omits the compass rose from a `--sheet` render. |
| `--no-scale-bar` | off | Omits the linear scale bar from a `--sheet` render. |
| `--no-title-block` | off | Omits the title and metadata block from a `--sheet` render. |
| `--national-language <code>` | the catalogue's, `eng` | ISO 639-2 language, such as `fra`, to prefer for chart text where the product's portrayal supports it (S-101, S-131). A bibliographic code such as `fre` is read as its terminology code. A feature with no name in that language shows its default name. |
| `--symbol-scale <factor>` | `1.0` | Multiplies the size of point symbols, soundings included. Must be greater than 0. |
| `--text-scale <factor>` | `1.0` | Multiplies the size of text labels. Must be greater than 0. |
| `--time-step <index>` | `0` | Zero-based time step for time-series datasets (S-104, S-111). |
| `--background <hex>` | transparent | Tile background, `#RRGGBB` or `#AARRGGBB`. |
| `--no-text` | off | Hides text. Same as `--hide text`. |
| `--hide <categories>` | none | Hides drawing-instruction categories, comma-separated: `text`, `points`, `lines`, `areas`. |
| `--basemap <mode>` | `none` | `offline` draws the bundled Natural Earth land layer under the chart. |
| `--display-mode <mode>` | `ice-concentration` | S-411 only. See [Sea-ice display modes](#sea-ice-display-modes). |
| `--display-category <category>` | `all` | Mariner setting: the ECDIS display category, `display-base`, `standard`, `other-information` or `all`. `all` still leaves out the viewing groups `--hide-viewing-groups` hides. |
| `--hide-viewing-groups <groups>` | `S-101:90000,90010,90011` | Mariner setting: the viewing groups to hide, as `SPEC:ID,ID,…`. Repeat it for another product. `none` shows every viewing group. The default hides what SoundCharts hides: the shallow-water pattern (90000), the data-quality (CATZOC) patterns (90010) and the low-accuracy marker (90011). |
| `--safety-contour <metres>` | `30` | Mariner setting: the safety contour. |
| `--safety-depth <metres>` | `30` | Mariner setting: the safety depth. Shallower soundings are emphasised. |
| `--shallow-contour <metres>` | `2` | Mariner setting: the shallow contour, used with `--four-shades`. |
| `--deep-contour <metres>` | `30` | Mariner setting: the deep contour, used with `--four-shades`. |
| `--four-shades` | off | Mariner setting: shades depth areas in four shades rather than two. |
| `--no-soundings` | off | Mariner setting: doesn't draw soundings. |
| `--no-shallow-water-dangers` | off | Mariner setting: doesn't emphasise isolated dangers in shallow water. |
| `--symbolized-boundaries` | off | Mariner setting: draws symbolized area boundaries rather than plain ones. |
| `--simplified-symbols` | off | Mariner setting: draws simplified point symbols rather than paper-chart ones. |
| `--full-light-lines` | off | Mariner setting: draws light sector legs to their full nominal range. |
| `--ignore-scamin` | off | Mariner setting: draws features at every scale, ignoring their scale minimum (SCAMIN). |
| `--depth-unit <unit>` | `metres` | Mariner setting: the unit depths are shown in, `metres`, `feet`, `fathoms-feet` or `fathoms`. |
| `--skip-empty` | off | Doesn't write tiles on which nothing was drawn. A web map shows a missing tile as empty. |
| `--metatile <tiles>` | `4` | Renders blocks of this many tiles square at once, then cuts them apart. |
| `--parallel <workers>` | processor count | Number of blocks rendered at once. |
| `-y`, `--yes` | off | Writes a tile set of more than 100,000 tiles without asking. |
| `--no-updates` | off | Tiles an S-101 base cell, given on its own, with `--layer` or loose in a folder, without its update files. |
| `--lua-engine <engine>` | `luacsharp` | The Lua engine that runs the portrayal rules: `luacsharp` or `moonsharp`. See [Lua engine](#lua-engine). |
| `--catalogue-version <version>` | `latest` | Which bundled catalogue edition draws S-101 charts: `latest`, `match` or a bundled version such as `2.0.0`. See [Catalogue version](#catalogue-version). |
| `--debug` | off | Prints full stack traces on error, and [logs](#logs) at `debug`, including portrayal and Lua diagnostics. |

### Tiles export examples

```bash
s100 tiles export enc.000 -o tiles/
s100 tiles export enc.000 -o chart.pmtiles --min-zoom 10 --max-zoom 15
s100 tiles export --layer enc.000 --layer bathy.h5 -o chart.pmtiles --tile-size 512
s100 tiles export exchange-set/ -o tiles/ --format webp --skip-empty
s100 tiles export enc.000 -o chart.mbtiles --max-zoom 16
s100 tiles export exchange-set/ -o chart.gpkg --format jpeg
s100 tiles export enc.000 -o chart.tif --max-zoom 15 --skip-empty
s100 tiles export --from exchange-set.zip -o night.pmtiles --bbox -1.5,50.0,-1.0,50.5 --palette night
```

To show a PMTiles archive in MapLibre GL JS, register the `pmtiles` protocol
from the PMTiles JavaScript library and add a raster source over your basemap:

```js
const protocol = new pmtiles.Protocol();
maplibregl.addProtocol("pmtiles", protocol.tile);

map.addSource("chart", {
  type: "raster",
  url: "pmtiles://https://example.com/chart.pmtiles",
  tileSize: 256,
});
map.addLayer({ id: "chart", type: "raster", source: "chart" });
```

Declare `tileSize: 256` for 512-pixel tiles too: they cover the same grid at
twice the pixel density. A folder of tiles is added the same way, with
`tiles: ["https://example.com/tiles/{z}/{x}/{y}.png"]` in place of `url`. The
host must answer HTTP range requests for PMTiles; most static hosts do. To try
an archive before you publish it, [`tiles serve`](#tiles-serve) it and use its
`archive.pmtiles` URL in place of the host's.

### Zoom levels

Each zoom level draws only what's visible at its scale: features outside
their scale minimum, and whole cells past their minimum display scale, are
left out. A zoom level's scale is measured at the centre latitude of the tiled
area, so it's the same in every tile and no feature is cut off at a tile edge.
The metadata records that latitude as `scaleLatitude`.

Where chart cells of different scales overlap, the finer cell hides the
coarser one at each zoom level where the finer cell draws. Zoomed out past
the finer cell's minimum display scale, the coarser cell shows in full again.

Without `--min-zoom`, the lowest zoom is the one nearest the coarsest cell's
minimum display scale. Without `--max-zoom`, the highest is one level past the
finest cell's compilation scale. Products without these scales, such as GML
products and coverages, start at the zoom where their extent fits in about one
tile and go six levels deeper, up to zoom 18.

With `--bbox`, datasets that can't draw in any of its tiles are closed before
they're portrayed, and `tiles export` says how many it left out. A dataset is
kept when its extent reaches the tiles that cover the box at the lowest zoom,
or the ring of tiles around them, so symbols and text near an edge tile are
drawn as they would be without `--bbox`. This saves time and memory when the
box covers a small part of a large folder. The default zoom range then comes
from the datasets that are kept. For a box that crosses the antimeridian,
every dataset is kept.

`tiles export` prints the number of tiles before it renders any. Each zoom level has
four times the tiles of the one before, so a set grows quickly. Above 100,000
tiles, `tiles export` asks before writing, or exits with code `2` when it can't ask.
Pass `--yes` to skip the question, or narrow `--bbox` or the zoom range.

### Tile set limits

- **One palette and time step.** A tile set holds one `--palette` and one
  `--time-step`. Run `tiles export` again for each one you need.
- **Coverages.** S-102, S-104 and S-111 are portrayed again for each zoom
  level, so grid sampling and current-arrow spacing suit its resolution.
- **S-101 updates.** As with `render`, the exchange-set form doesn't apply
  S-101 update files.

## tiles serve

```text
s100 tiles serve <tile-set> [options]
s100 tiles serve <dataset> [options]
s100 tiles serve --layer <dataset> [--layer <dataset> ...] [options]
s100 tiles serve <exchange-set> [options]
s100 tiles serve <folder> [options]
```

`tiles serve` serves raster tiles over HTTP on the standard XYZ URLs, so a web
map running on this computer can use them as a tile source. It serves either:

- **A built tile set**: a `{z}/{x}/{y}` folder, a `.pmtiles` archive, a
  `.mbtiles` database or a `.gpkg` GeoPackage that [`tiles export`](#tiles-export)
  or another tool wrote. A GeoPackage must hold tiles in EPSG:3857 on the Web
  Mercator grid, as `tiles export` and GDAL's `GoogleMapsCompatible` tiling
  scheme write them. The tile set is read at each request, so if you export it again while
  it's served, the next request sees the new tiles. A `.pmtiles`, `.mbtiles` or `.gpkg`
  file keeps serving its old tiles until the new export is finished. Only PNG, JPEG and WebP
  raster tiles are served, not vector tiles.
- **Datasets**, rendered when each tile is first asked for. It takes the same
  inputs and display options as `tiles export`: one dataset, repeated
  `--layer`, an exchange set, or a folder of datasets. Nothing has to be built
  in advance, and the tiles are the same as an export of the same datasets
  would hold.

A folder is served as a built tile set only when it looks like one: it holds a
`tiles.json`, or numbered `{z}/{x}` subfolders. Any other folder is searched for
datasets, as `tiles export` searches it.

When it renders datasets, `tiles serve` renders the block of `--metatile` ×
`--metatile` tiles around a requested tile and keeps every tile of the block in
memory, up to `--cache-mb`, so neighbouring tiles come back at once. At most
`--parallel` blocks render at a time. With `--verbose`, it logs a line for
each block it renders: the zoom and tiles, the time spent waiting for a render
slot, preparing the zoom level, drawing and encoding, the chart cells drawn and
held open, and how many requests waited on it.

Chart cells (S-57, S-101 and S-401) aren't portrayed when the server starts.
It opens each one to index its extent, display scales and data coverage, then
closes it, and it is listening once the index is built. A block opens and
portrays only the cells whose extent comes within a tile of it and that draw at
its zoom. The server keeps portrayed cells within `--dataset-memory-mb` and
closes the least recently used ones past it. By default that is a third of the
memory available to the process, which follows a container's limit. A block
whose cells take more than the whole budget answers `503`, and the server
prints how much they need and which option to raise. Other datasets
(coverages, GML products, weather) are portrayed when the server starts, as
before. The design is in
[`docs/design/tiles-lazy-datasets.md`](design/tiles-lazy-datasets.md).

While it serves datasets, `tiles serve` checks their files every `--refresh`
seconds (default 10) and reopens them when they change: when you copy in a new
edition, add S-101 update files, or add or remove datasets in a served
exchange set or folder. It
waits until a change has held for two checks in a row, so a file still being
copied isn't read half-written. The new data is opened and portrayed while the
old keeps serving, then tiles are rendered from it with an empty cache. If it
can't be opened, the old data keeps serving until the files change again.
`--refresh 0` turns the checks off. A built tile set needs none: it's read at
each request. A served `.zip` exchange set is read while it's open, so replace it
by moving the new file over it rather than writing into it.

When rendering datasets, the server publishes the data revision: the
fingerprint the `--cache-dir` tiles are kept under (see below), 32 hexadecimal
characters that change whenever a dataset or a setting that changes pixels
does, including when `--refresh` reopens changed datasets. It's in
`s100.revision` in the TileJSON, in the `updateSequence` attribute of the WMS
and WMTS capabilities, and in the `S100-Revision` header of `/healthz`. A client
that keeps its own tile cache, such as ArcGIS Pro for WMTS, can poll it and put
it in its tile URLs (as an extra query parameter, which the server ignores) to
fetch fresh tiles after a change. A built tile set has no revision.

With `--cache-dir`, rendered tiles are also kept in that folder (in its
`served` subfolder), so they come
back without rendering after a restart. They're stored under a fingerprint of
the data and settings: each input file's path, size and write time (S-101
update files and the whole of an exchange set or folder included), the display and
format options, and the `s100` version. Change any of them and new tiles are
rendered, so a kept tile is never stale. The folder holds up to
`--cache-dir-mb`, least recently used tiles going first, including those of
data or settings you no longer serve. `--clear-cache` empties it before
serving. Only the `served` subfolder is read or deleted, so other files in the
folder are left alone, and several servers can share one folder. The zoom levels and the area served are
worked out as for `tiles export`, and `--min-zoom`, `--max-zoom` and `--bbox`
narrow them. `--palette` sets the palette of the plain tile URLs; the other
palettes are served too, under their own URLs.

The server has these routes:

- `{z}/{x}/{y}.png` (or `.jpg`, `.webp`), the tiles. Rows are numbered from
  the north for every container, MBTiles included. When rendering datasets,
  `{z}/{x}/{y}@2x.png` is the same tile at 512 pixels, for high-DPI screens;
  see [High-DPI tiles](#high-dpi-tiles). Each tile has an `ETag` so
  browsers can revalidate it. A tile with nothing on it, or outside the tile
  set, answers `204 No Content`, which web maps show as empty.
- `tiles.json`, a [TileJSON](https://github.com/mapbox/tilejson-spec) document
  with the zoom levels, bounds and display settings, and an absolute tile URL.
- When rendering datasets, `day/`, `dusk/` and `night/` hold the same two
  routes in that palette, for example `night/{z}/{x}/{y}.png` and
  `night/tiles.json`. Each palette is portrayed the first time it's asked for.
- When rendering datasets, `settings/{hash}` registers a set of mariner
  settings, served as the style `{palette}-{hash}`, for example
  `day-a1b2/{z}/{x}/{y}.png`. See [Mariner settings](#mariner-settings).
- When rendering time-varying datasets (S-104, S-111, weather, tropical
  cyclones), a `t` query parameter on either route picks the time, for example
  `{z}/{x}/{y}.png?t=2026-03-21T07:00Z`. The time is ISO 8601, UTC unless it
  says otherwise. Each dataset picks what it draws by its own time selection,
  as the viewer's map does (see [Time selection](#time-selection)): a tropical
  cyclone draws the storm at the time itself, an S-104 or ice chart its step at
  or before it, and an S-111 its nearest step. The TileJSON lists every step in
  `s100.times`, and with `t` it names the time drawn in `s100.time` and carries
  it in its tile URL. Without `t`, `--time-step` applies. A `t` that isn't a
  time answers `400 Bad Request`; datasets that don't vary with time ignore it.
- The TileJSON lists each time-varying dataset in `s100.datasets` with its
  file `name`, `spec` and `timeSelection` (`nearest`, `atOrBefore` or
  `continuous`), and, with `t`, the step it draws in `time`, `null` when it has
  no data at that time.
- With `--strict-time`, a `t` (or WMS/WMTS `TIME`) outside a time-varying
  dataset's validity draws nothing for that dataset, instead of holding its
  step however far away: more than the validity from its nearest step
  (`nearest`), more than the validity after its last step at or before the time
  (`atOrBefore`), or inside a gap in its steps. A tropical cyclone still draws
  its cone and track at any time. The validity is the dataset's own, or else
  the median interval between its steps (an hour for a single step), as in
  the viewer. A tile on which nothing draws answers `204 No Content`. The
  TileJSON then sets `s100.strictTime`. When the datasets draw other than at
  their steps nearest `s100.time`, `s100.time` and the tile URL keep the `t`
  asked for.
- When rendering S-124 navigational warnings, a `t` (or WMS `TIME`, or the
  WMTS `Time` dimension) draws only the warnings in force at that instant, as
  the viewer's map does at its view time: a warning that has ended, been
  cancelled or dropped from the latest in-force bulletin, or isn't in force
  yet, isn't drawn (S-98 §12.12). Without a time every warning draws, as
  before. Times at which the same warnings are in force share their tiles, and
  the TileJSON for such a `t` keeps it in `s100.time` and its tile URL. With
  S-124 alone there are no time steps to list, so the capabilities advertise
  no `Time` dimension; a client still sends `TIME=` (WMS, WMTS KVP) or `t`.
- With `--overview`, tiles below the datasets' minimum zoom show where the
  datasets are instead of answering `204`. See
  [Overview below the minimum zoom](#overview-below-the-minimum-zoom).
- When serving a `.pmtiles` archive, `archive.pmtiles`, the archive itself,
  with HTTP range requests, so a PMTiles client such as MapLibre's
  `pmtiles://` protocol reads it as it would from a static host. Use it to
  check an archive before you publish it. Its `ETag` and `Last-Modified`
  change when the archive is exported again, so a client notices the new file
  rather than mixing parts of the two. The TileJSON names it in
  `s100.pmtilesUrl`.
- `wmts/1.0.0/WMTSCapabilities.xml`, an [OGC WMTS 1.0.0](#wmts) capabilities
  document, and `wmts`, the same service in the KVP encoding, so GIS desktops
  such as QGIS and ArcGIS Pro can add the tiles.
- `wms`, an [OGC WMS 1.3.0](#wms) service: GetCapabilities, GetMap, and,
  when rendering datasets, GetFeatureInfo and [GetLegendGraphic](#legends).
- With `--manage-datasets`, a `POST` or `DELETE` of `datasets` adds or
  removes datasets. See [Add and remove datasets](#add-and-remove-datasets).
- With `--layers-by product`, or datasets added to a named layer, each
  layer's tiles and TileJSON under `layers/{layer}/`, as the tiles of every
  dataset are under the root. See [WMTS layers](#wmts-layers).
- `/`, a preview page that shows the tiles over OpenStreetMap, with a palette
  menu when rendering datasets and a time menu when they vary with time. It loads MapLibre GL JS and the basemap from
  the internet. Pass `--no-viewer` to turn it off.
- `/healthz`, which answers `200 OK` with the text `ok` while the server runs.
  It never has a token. When rendering datasets, its `S100-Revision` header
  holds the data revision. See [`health`](#health).

Every response allows any origin, so a page served from another port can use
the tiles.

By default only this computer can connect. With `--host 0.0.0.0`, other
computers can, and `tiles serve` adds a random access token to every URL unless
you pass `--token` or `--no-token`. It prints the tile URL, the TileJSON URL
and the preview URL for each network address. They include a token it
generated, but show one you pass with `--token` as `***`.

The options below are the server's own. When rendering datasets, the
[`tiles export` options](#tiles-export-options) for inputs, zoom levels, the
area, the tile format and display settings apply too; the output options
(`-o`, `--container`, `--skip-empty`, `--yes`) don't.

| Option | Default | Description |
|---|---|---|
| `--host <address>` | `127.0.0.1` | The address to listen on. `0.0.0.0` accepts other computers. |
| `--port <port>` | `8200` | The port. `0` picks a free one. |
| `--token <token>` | generated for a non-loopback host | An access token that becomes part of every URL. Letters, digits, `-` and `_`. |
| `--no-token` | off | Serves without a token, even on a non-loopback address. |
| `--no-viewer` | off | Doesn't serve the preview page. |
| `--ready-json` | off | When the server is listening, also prints one line of JSON with the bound port and URLs. See [Run under a supervising process](#run-under-a-supervising-process). |
| `--cache-mb <megabytes>` | `256` | When rendering datasets, the most memory rendered tiles are kept in. |
| `--dataset-memory-mb <megabytes>` | a third of the memory available | When rendering datasets, the most memory the open, portrayed chart cells take. The least recently used are closed past it; a block that needs more answers `503`. |
| `--refresh <seconds>` | `10` | When rendering datasets, how often their files are checked for changes. `0` never checks. |
| `--strict-time` | off | When rendering datasets, a time outside a time-varying dataset's validity (its own, or else the median interval between its steps) draws nothing for it, instead of holding its step however far away. See [Time selection](#time-selection). |
| `--manage-datasets` | off | When rendering datasets, accepts requests to add and remove datasets while serving. See [Add and remove datasets](#add-and-remove-datasets). |
| `--overview` | off | When rendering datasets, draws each dataset's coverage outline and name below their minimum zoom instead of nothing, and advertises WMS and WMTS down to zoom 0. See [Overview below the minimum zoom](#overview-below-the-minimum-zoom). |
| `--layers-by <grouping>` | `none` | When rendering datasets, also serves them as a WMTS layer per group, each with its own time steps and extent: `product`, or `none`. See [WMTS layers](#wmts-layers). |
| `--cache-dir <folder>` | none | When rendering datasets, also keeps rendered tiles in this folder, across runs. |
| `--cache-dir-mb <megabytes>` | `1024` | The most disk space the `--cache-dir` tiles take. |
| `--clear-cache` | off | Deletes the tiles cached in `--cache-dir` before serving. |
| `--log-level <level>` | `information` | The least severe log entries written, overall or for a category. Repeatable. See [Logs](#logs). |
| `--verbose` | off | The same as `--log-level debug`. When rendering datasets, that includes a line for each block rendered, with where its time went. |
| `--log-format <format>` | `text` | `text`, or `json` for one JSON object per line. |

```bash
s100 tiles serve chart.pmtiles
s100 tiles serve chart.mbtiles --port 9000
s100 tiles serve chart.gpkg
s100 tiles serve tiles/ --host 0.0.0.0
s100 tiles serve enc.000
s100 tiles serve --layer enc.000 --layer bathy.h5 --palette night
s100 tiles serve exchange-set/ --only S101 --max-zoom 16
s100 tiles serve exchange-set/ --cache-dir ~/.cache/s100-tiles
```

To use the tiles in MapLibre GL JS, add a raster source from the TileJSON URL:

```js
map.addSource("chart", {
  type: "raster",
  url: "http://127.0.0.1:8200/tiles.json",
  tileSize: 256,
});
map.addLayer({ id: "chart", type: "raster", source: "chart" });
```

In Leaflet, use the tile URL:
`L.tileLayer("http://127.0.0.1:8200/{z}/{x}/{y}.png").addTo(map)`.

### Text or symbols too small

`--text-scale` multiplies the size of text labels, and `--symbol-scale` the
size of point symbols and soundings, whose digits are symbols. Set both to
enlarge everything:

```bash
s100 tiles serve exchange-set/ --symbol-scale 1.5 --text-scale 1.5
```

Line widths, and the distance between a label and its symbol, don't change, so
labels can crowd much larger symbols. `tiles export` and `render` take the same
options.

If text is blurry rather than small, the map is probably stretching 256-pixel
tiles on a high-DPI display. Use [high-DPI tiles](#high-dpi-tiles).

### High-DPI tiles

On a high-DPI display, such as one scaled 2x, a map that stretches 256-pixel
tiles shows soft text and lines. When it renders datasets, `tiles serve` also
serves 512-pixel tiles of the same 256-pixel grid: each covers the same area
at the same zoom as the 256-pixel tile, with symbols, text and line widths
drawn at twice the pixel density, as
[`tiles export --tile-size 512`](#tiles-export-options) writes them. They
aren't 256-pixel tiles enlarged.

Ask for them by adding `@2x` to the row in any tile URL, for example
`{z}/{x}/{y}@2x.png`, `night/{z}/{x}/{y}@2x.png` or
`layers/{layer}/{z}/{x}/{y}@2x.png`. So one server answers both 1x and 2x
clients:

- **TileJSON:** add `scale=2` to a TileJSON URL, as in
  `tiles.json?scale=2`, for a document whose tile URL has `@2x` and whose
  `tileSize` is `512`. The TileJSON lists the pixel ratios served in
  `s100.pixelRatios`, `[1, 2]`.
- **MapLibre GL JS:** use the `scale=2` TileJSON on a high-DPI screen, and
  declare `tileSize: 256` for the source either way, so each tile fills 256
  CSS pixels and the screen's extra pixels show the detail:

  ```js
  const scale = window.devicePixelRatio > 1 ? "?scale=2" : "";
  map.addSource("chart", {
    type: "raster",
    url: "http://127.0.0.1:8200/tiles.json" + scale,
    tileSize: 256,
  });
  ```

  The preview page does this.
- **Leaflet:** put `{r}` after the row in the tile URL. Leaflet replaces it
  with `@2x` on a high-DPI screen and with nothing otherwise:
  `L.tileLayer("http://127.0.0.1:8200/{z}/{x}/{y}{r}.png")`. Don't also pass
  `detectRetina`, which asks for the next zoom's tiles instead.

`--tile-size 512` makes the 512-pixel tiles the plain `{z}/{x}/{y}` tiles, for
a client that can't ask for `@2x`, such as one that uses WMTS:

```bash
s100 tiles serve exchange-set/ --tile-size 512 --cache-dir ~/.cache/s100-tiles
```

- **WMTS:** the `WebMercatorQuad` matrices have 512-pixel tiles at half the
  scale denominator of each zoom, for every layer and style. They're no
  longer the well-known `GoogleMapsCompatible` scale set, so a client that
  matches tiles by scale shows each zoom's tiles at their own scale. WMTS
  has no `@2x` tiles; its tile size is the `--tile-size`.
- **XYZ and TileJSON:** the TileJSON says `tileSize: 512`. Declare
  `tileSize: 256` for the source in the web map, as above. `@2x` serves the
  same tiles.

WMS GetMap needs neither: it draws at the resolution a client asks for with
`DPI`, `MAP_RESOLUTION` or `FORMAT_OPTIONS=dpi:N`.

A 512-pixel tile takes four times the pixels, so it takes more of `--cache-mb`
and `--cache-dir-mb`, and a `--metatile` block of them takes four times the
memory while it renders. `@2x` tiles are cached apart from the tiles of the
served size, and tiles cached in `--cache-dir` with one `--tile-size` aren't
reused with the other. A built tile set has the one size it was built at, so
`tiles serve` answers `404 Not Found` for its `@2x` tiles.

### Mariner settings

When `tiles serve` renders datasets, one server can serve the chart with
several sets of mariner settings, as the viewer's Mariner settings and display
category choose them. The [mariner setting options](#tiles-export-options)
(`--display-category`, `--safety-contour` and the rest) set those of the plain
tile URLs. Without them the tiles show every viewing group except the ones
SoundCharts hides by default: the S-101 shallow-water pattern, the
data-quality (CATZOC) patterns and the low-accuracy marker (viewing groups
90000, 90010 and 90011). Pass `--hide-viewing-groups none` to draw them.

A client registers another set with a `PUT` of a JSON object to
`settings/{hash}`. It picks the hash, 1 to 64 letters, digits or `_`, for
example a hash of the settings. Every value is optional, and one left out
takes the server's own:

```bash
curl -X PUT http://127.0.0.1:8200/settings/a1b2 \
  -H "Content-Type: application/json" \
  -d '{ "displayCategory": "Standard", "safetyContour": 10, "fourShades": true }'
```

| Name | Value |
|---|---|
| `displayCategory` | `DisplayBase`, `Standard`, `OtherInformation` or `All`. |
| `safetyContour`, `safetyDepth`, `shallowContour`, `deepContour` | Depths in metres, from 0 to 12000. |
| `fourShades`, `soundings`, `shallowWaterDangers`, `plainBoundaries`, `simplifiedSymbols`, `fullLightLines`, `ignoreScaleMinimum` | `true` or `false`. |
| `depthUnit` | `Metres`, `Feet`, `FathomsFeet` or `Fathoms`. |
| `hiddenViewingGroups` | The viewing groups to hide, per product, such as `{ "S-101": [90010] }`. `{}` hides none. |

The set is then served in each palette as the style `{palette}-{hash}`, such
as `day-a1b2` or `night-a1b2`:

- on the tile URLs, as `day-a1b2/{z}/{x}/{y}.png` and `day-a1b2/tiles.json`,
- as a [WMTS](#wmts) style, and
- as a [WMS](#wms) `STYLES` value.

The WMTS and WMS capabilities list the registered styles. Each set is
portrayed the first time it's asked for, and its tiles are cached like the
others, under its values, so sets with the same values share them.

The `PUT` answers `201 Created` for a new hash and `200 OK` when the hash is
already registered with the same values, both with the hash, its values and
its styles. It answers `409 Conflict` when the hash is registered with other
values (a hash names one set for the life of the server, so a cached tile is
never stale), `400 Bad Request` for an unknown name or a value of the wrong
type, and `507 Insufficient Storage` past 256 sets. A `GET` of
`settings/{hash}` returns the set, or `404 Not Found`. Registered sets last
until the server stops, and survive the datasets being reloaded. A style whose
hash isn't registered answers `404 Not Found` on the tile URLs and an exception
on WMTS and WMS. A built tile set has no mariner settings; export one per set
with the same options instead.

### Dataset metadata

When `tiles serve` renders datasets, `datasets` describes each of them, so a
client needn't open the datasets itself. `tiles.json` points to it in
`s100.datasetsUrl`. The document lists the datasets served now, so it follows
a reload; a built tile set has none, and `datasets` answers
`404 Not Found`.

```json
{
  "notForNavigation": true,
  "datasets": [
    {
      "id": "111US00_DBOFS_20260320T18Z_US4DE1BB",
      "file": "111US00_DBOFS_20260320T18Z_US4DE1BB.h5",
      "product": "S-111",
      "edition": "1.0.0",
      "producer": "US00",
      "bounds": [-75.5999985, 38.7000008, -75.2999649, 39.0000343],
      "coverage": { "type": "MultiPolygon", "coordinates": [ ... ] },
      "coverageSource": "bounds",
      "times": ["2026-03-20T19:00:00Z", "2026-03-20T20:00:00Z", ...],
      "issueTime": "2026-03-20T19:22:48Z",
      "dataDynamicity": { "code": 5, "value": "hydrodynamicForecast", "label": "Forecast" },
      "notForNavigation": true
    }
  ]
}
```

| Member | Content |
|---|---|
| `id` | The file name without its extension, with `-2`, `-3`, … when names repeat. |
| `file` | The file name. |
| `product`, `edition` | The product specification, such as `S-111`, and the edition the dataset declares, or `null`. |
| `producer` | The producer code from the file name, by the product's naming convention: `US00` from `111US00_…`, `US` from the S-57 cell `US5MA1BO.000`. `null` when the name doesn't follow it. |
| `bounds` | The dataset's own WGS-84 bounds, `[west, south, east, north]` as in TileJSON, or `null` when unknown. Use these, not the union in `tiles.json`, to zoom to a dataset. |
| `coverage` | A GeoJSON MultiPolygon in WGS-84: the declared data coverage (S-101 `DataCoverage`, S-57 `M_COVR`) with its holes, or else the bounds. |
| `coverageSource` | `dataCoverage` or `bounds`, for where `coverage` came from. |
| `times` | The dataset's time steps in UTC, ascending; empty when it doesn't vary with time. |
| `issueTime` | When a time-varying dataset was issued (a forecast's run), or `null`. |
| `timeSelection` | How a time-varying dataset picks what it draws at a time: `nearest`, `atOrBefore` or `continuous`. See [Time selection](#time-selection). Present only for a time-varying dataset. |
| `timeRange` | `[start, end]` in UTC: the span in which a time-varying dataset draws data tied to a time with `--strict-time`, as the viewer's timeline shows it. For a tropical cyclone, from the first best-track point to the last forecast point. Present only for a time-varying dataset. |
| `dataDynamicity` | How S-104 water levels and S-111 currents were produced: the S-104 `dataDynamicity` code, its name (`observation`, `astronomicalPrediction`, `analysisOrHybrid`, `hydrodynamicHindcast` or `hydrodynamicForecast`) and the viewer's label (`Observed`, `Predicted`, `Analysis`, `Hindcast` or `Forecast`). `null` when the dataset doesn't say. |
| `layer` | The [WMTS layer](#wmts-layers) the dataset is in besides `s100`, or `null` for none. Present only when the server has such layers. |
| `notForNavigation` | Always `true`: nothing `tiles serve` serves is for navigation. |

### Time selection

A time asked for with `t`, WMS `TIME` or the WMTS `Time` dimension draws each
time-varying dataset as the viewer's map does at the same time. Each dataset
says how it picks what it draws (its `timeSelection` in `/datasets` and
`s100.datasets`):

| Selection | Datasets | Draws |
|---|---|---|
| `continuous` | Tropical cyclone advisories | The time itself, to the minute: the storm at its best-track position before the advisory, estimated between forecast points after it. Before the first best-track point or after the last forecast point, the cone and track without the storm. |
| `atOrBefore` | S-104, S-411, S-412, CAP, coded surface analyses | Its latest step at or before the time, never a later one. Before its first step, nothing. |
| `nearest` | S-111, GRIB2 and NetCDF weather, and others | Its nearest step, before or after. |

Without `--strict-time`, a step is held however far from the time. With it, a
step draws only within the dataset's validity, and the dataset draws nothing
outside it. Times that draw the same steps share their tiles; a `continuous`
dataset's time is rounded down to the minute, so times in the same minute
share theirs.

### Overview below the minimum zoom

The chart is drawn from a minimum zoom level that suits the datasets' scale,
for a harbour cell about zoom 12. Below it the tiles are empty, the WMS
capabilities give the minimum zoom's scale as `MaxScaleDenominator`, and
GIS clients hide the layer, so a user who zooms out loses sight of where the
charts are. With `--overview`, the server draws an overview there instead:

```bash
s100 tiles serve ./ENC_ROOT --overview
```

- Below the chart's minimum zoom, XYZ and WMTS tiles and WMS GetMap draw each
  dataset's coverage, outlined and lightly filled in magenta (dimmer at dusk
  and night), with its name (the `id` of [Dataset metadata](#dataset-metadata)).
  The coverage is the one `datasets` gives: the declared data coverage, or the
  dataset's bounds when it declares none. A dataset too small to outline at a
  zoom is drawn as a small square. Names are left out where they would overlap
  one already drawn, the first dataset's first.
- A tile with no coverage on it still answers `204 No Content`.
- `tiles.json` gives `minzoom` 0, the chart's minimum zoom in
  `s100.chartMinzoom` and the overview's zoom range in `s100.overview`. The
  WMS layer's `MaxScaleDenominator` and the WMTS `TileMatrixSetLimits` reach
  zoom 0 to match, so clients keep the layer visible.
- The overview is the same for every set of mariner settings and at every
  time, and follows the datasets when `--refresh` reloads them or
  `--manage-datasets` changes them.
- The [legends](#legends) describe the chart only; they have no row for the
  overview outline.
- With `--layers-by`, each [WMTS layer](#wmts-layers) has its own overview
  below its own minimum zoom, of the datasets in that layer only, on its
  `layers/{layer}/` tiles and its WMTS layer; its TileJSON and
  `TileMatrixSetLimits` reach zoom 0 in the same way.

It is off by default, because it changes what existing clients get below the
minimum zoom. Without it, a client that wants footprints can draw the
coverage polygons from `datasets` itself, as a separate layer, and show the
chart from `s100.chartMinzoom` (or the `minzoom` without `--overview`) up.
It applies only when rendering datasets; a built tile set has no coverage to
draw.

### Run under a supervising process

A program that starts `tiles serve` itself, such as a GIS add-in, can pass
`--port 0` to get a free port and `--ready-json` to learn which one. When the
server is listening, `tiles serve` then prints one line of JSON on standard
output, before the usual start-up text:

```json
{"event":"ready","host":"127.0.0.1","port":49731,"token":null,"baseUrl":"http://127.0.0.1:49731/","tiles":"http://127.0.0.1:49731/{z}/{x}/{y}.png","tilesHighDpi":"http://127.0.0.1:49731/{z}/{x}/{y}@2x.png","tileJson":"http://127.0.0.1:49731/tiles.json","wmts":"http://127.0.0.1:49731/wmts/1.0.0/WMTSCapabilities.xml","wms":"http://127.0.0.1:49731/wms","healthz":"http://127.0.0.1:49731/healthz","preview":"http://127.0.0.1:49731/"}
```

Read standard output until a line starts with `{` and parse it. Lines printed
while datasets are portrayed can come before it. [Log entries](#logs) follow
it; the server keeps running if you stop reading them. With `--log-format json`,
log entries start with `{` too, so look for the line with `"event":"ready"`. The
members are:

| Member | Content |
|---|---|
| `event` | Always `ready`. |
| `host` | The address to connect to: the `--host` address, or `127.0.0.1` (`::1`) when listening on `0.0.0.0` (`::`). |
| `port` | The bound port. |
| `token` | The access token, or `null` when there's none. |
| `baseUrl` | The base URL, with the token. |
| `tiles` | The XYZ tile URL template. |
| `tilesHighDpi` | The URL template of the 512-pixel [`@2x` tiles](#high-dpi-tiles), or `null` when serving a built tile set. |
| `tileJson`, `wmts`, `wms` | The TileJSON, WMTS capabilities and WMS URLs. |
| `pmtiles` | The URL of the served PMTiles archive's file, or `null` when not serving a `.pmtiles` archive. |
| `healthz` | The [health check](#health) URL, which has no token. |
| `preview` | The preview page URL, or `null` with `--no-viewer`. |

```bash
s100 tiles serve exchange-set/ --port 0 --ready-json
```

### Add and remove datasets

With `--manage-datasets`, a client can change the datasets `tiles serve`
renders without restarting it, with a `POST` or `DELETE` of `datasets`.
Like every other route it lives under the token, if there is one. Without
the option the datasets can't be changed.

A `GET` of `datasets` describes the datasets served, with or without the
option; see [Dataset metadata](#dataset-metadata).

- `POST datasets` with `{"paths": ["…"]}` (or `{"path": "…"}`) adds
  datasets. The paths are files on the server's computer, relative to the
  folder it was started in unless absolute. A dataset in a served `.zip` is
  named by the archive's path followed by the entry's, and can be added only
  after it was removed. Those already served are left as they are. With `"layer": "…"`, every dataset named, added or already
  served, is put in that [WMTS layer](#wmts-layers), whatever `--layers-by`
  says. A layer is named with 1 to 64 letters, digits, `_`, `-` and `.`,
  starting with a letter or digit, and can't be `s100`.
- `DELETE datasets` with the same body removes datasets. Any served dataset
  can be removed, including one of those it started with, but at least one
  must remain.

The body must be sent as `application/json`. Each request answers with the
datasets then served, in drawing order, each with its `path`, file `name`
and `spec`, and its `layer` when there are layers:

```bash
curl -X POST http://127.0.0.1:8200/datasets \
  -H "Content-Type: application/json" \
  -d '{ "paths": ["/charts/US5MA1BO.000"] }'
```

```json
{
  "datasets": [
    { "path": "/charts/US4MA1BO.000", "name": "US4MA1BO.000", "spec": "S-57" },
    { "path": "/charts/US5MA1BO.000", "name": "US5MA1BO.000", "spec": "S-57" }
  ]
}
```

A change opens and portrays the new set of datasets while the old one keeps
serving, and the request returns once the new set serves. The TileJSON, WMTS
and WMS documents and the [dataset metadata](#dataset-metadata) then describe
it: its area, zoom levels and time steps. Its
data revision (`s100.revision` in the TileJSON, `updateSequence` in the
capabilities, the `S100-Revision` header on `/healthz`) changes too, and is
the same again when the set is. Changes are made one at a time. A request answers `400 Bad Request`
for a malformed body, a path that isn't a file or a file that isn't a dataset,
`404 Not Found` for removing a dataset that isn't served, `409 Conflict` for
removing every dataset, `415 Unsupported Media Type` for a body that isn't
JSON, and `422 Unprocessable Entity` when the new set can't be opened; the old
set then keeps serving. Each error response has an `error` member saying why.

Each tile is cached under the datasets that reach it (those whose extent comes
within a tile of its block), not under every dataset served, in memory and in
`--cache-dir`. Adding a cell therefore renders only the tiles it reaches, and
the others are served from the cache. The latitude the zoom levels' scales are
measured at is kept from the datasets the server started with, so adding a
dataset elsewhere doesn't change how the others draw; it can differ slightly
from a server started with the new set. A dataset whose extent isn't known
reaches every tile. `--refresh` still reopens the datasets when their files
change, the added ones included.

Changes last until the server stops. To serve the same set again after a
restart, pass it on the command line. A removed dataset leaves its layer; one
added again without `layer` goes back to the layer `--layers-by` gives it.

### WMTS

`tiles serve` is also an OGC WMTS 1.0.0 service, for GIS desktops and
libraries that add tiles from a capabilities document. Its URL is printed at
startup:

```text
http://127.0.0.1:8200/wmts/1.0.0/WMTSCapabilities.xml
```

- **QGIS:** choose **Layer > Add Layer > Add WMS/WMTS Layer**, add a
  connection with the capabilities URL, connect, and add the `s100` layer.
- **ArcGIS Pro:** choose **Insert > Connections > Server > New WMTS Server**
  and enter the capabilities URL.
- **GDAL:** open `WMTS:http://127.0.0.1:8200/wmts/1.0.0/WMTSCapabilities.xml`.

The service has one layer, `s100`, on the `WebMercatorQuad` tile matrix set
in EPSG:3857. The tile matrices are numbered by zoom level, from 0 to the
maximum zoom, so a WMTS tile is the XYZ tile of the same zoom, column and row.
With `--tile-size 512`, the matrices have 512-pixel tiles (see
[High-DPI tiles](#high-dpi-tiles)). Below the minimum zoom the tiles are empty, as on the XYZ URLs, so zoom in to
see the chart; with `--overview` they show the datasets' coverage and names
(see [Overview below the minimum zoom](#overview-below-the-minimum-zoom)). When rendering datasets, each palette is a WMTS style and the
`--palette` one is the default, and each registered set of
[mariner settings](#mariner-settings) adds a style per palette; a built tile
set has one style, `default`.
For time-varying datasets (S-104, S-111), a `Time` dimension lists the time
steps as `Value`s and defaults to `--time-step`. A client may also ask for a
time between them: each dataset then draws by its
[time selection](#time-selection), so a tropical cyclone moves smoothly
between forecast points. `/datasets` gives each dataset's `timeSelection`
and `timeRange`.

Tiles are served in both WMTS encodings:

- **KVP:** `wmts?SERVICE=WMTS&REQUEST=GetTile&LAYER=s100&STYLE=night&TILEMATRIXSET=WebMercatorQuad&TILEMATRIX=13&TILEROW=2750&TILECOL=4066`,
  with `TIME=` for a time step.
- **RESTful:** `wmts/1.0.0/s100/{Style}/WebMercatorQuad/{TileMatrix}/{TileRow}/{TileCol}.png`,
  with a `{Time}` segment after the style for time-varying datasets.

When rendering datasets, each style has a `LegendURL`: the WMS
[GetLegendGraphic](#legends) image of its key.

A request the service can't answer gets an OWS exception report that names
the parameter at fault. The service has no GetFeatureInfo; use [WMS](#wms)
to identify features.

#### WMTS layers

When it renders datasets, `tiles serve` can also serve them as several WMTS
layers, one per group of datasets, so a GIS client can add, hide and step
through each on its own, for example the chart, water levels and currents,
from one server. The `s100` layer of every dataset stays as it is, so clients
that use it see no change.

- `--layers-by product` puts each dataset in the layer of its product:
  `chart` for S-57, S-101 and S-102, and the product without its hyphen for
  the rest (`S104`, `S111`, `S124`, …).
- With [`--manage-datasets`](#add-and-remove-datasets), a client puts datasets
  in a layer it names by adding them with `"layer": "…"`. That works with or
  without `--layers-by`, and wins over it.

Without `--layers-by` and without layers named by a client, the capabilities
have the `s100` layer only, as before. The groups aren't the default because
each layer is a scene of its own to compose (the vector datasets' portrayals
are shared) and because, with one product, its layer would repeat `s100`.

Each layer draws only its datasets, in the same styles, zoom range and tile
matrix set as `s100`, and its styles link the same [legends](#legends),
of every dataset. In the capabilities it has its own extent, the union of
its datasets' bounds, and its own `Time` dimension, listing only its
datasets' time steps, or none when they don't vary with time. Its tiles are
at `wmts/1.0.0/{layer}/…` and `LAYER={layer}` like `s100`'s. A time draws
each of the layer's datasets by its [time selection](#time-selection). For XYZ clients, `tiles.json` lists the
layers in `s100.layers`, each with the URL of its own TileJSON,
`layers/{layer}/tiles.json` (or `layers/{layer}/{palette}/tiles.json`), whose
tiles are `layers/{layer}/{z}/{x}/{y}.png`; it names the layer in `s100.layer`.
The [dataset metadata](#dataset-metadata) gives each dataset's `layer`.

```bash
s100 tiles serve --layer enc.000 --layer water-levels.h5 --layer currents.h5 --layers-by product
```

[WMS](#wms) still has the one layer, `s100`, of every dataset.

### WMS

`tiles serve` is also an OGC WMS 1.3.0 service, for clients that ask for one
image of the area they show, and to identify what's at a point. Its URL is
printed at startup:

```text
http://127.0.0.1:8200/wms
```

- **QGIS:** choose **Layer > Add Layer > Add WMS/WMTS Layer**, add a
  connection with the URL, connect, and add the `s100` layer. With the
  **Identify Features** tool, click the chart to see what's there.
- **ArcGIS Pro:** choose **Insert > Connections > Server > New WMS Server**
  and enter the URL.
- **GDAL:** open `WMS:http://127.0.0.1:8200/wms?SERVICE=WMS&REQUEST=GetCapabilities`.

The service has one layer, `s100`, in EPSG:3857, EPSG:4326 and CRS:84. As for
WMTS, each palette is a style, the `--palette` one first and the default,
each registered set of [mariner settings](#mariner-settings) adds a style per
palette, and S-104 and S-111 time steps are a `time` dimension.

**GetMap** draws its image from the same tiles the XYZ URLs serve, stitched
and resampled to the requested area and size, at the zoom level a WMTS client
shows at the same scale, so WMS and WMTS show the same features (SCAMIN) at
the same scale:

- WMTS clients read each tile matrix's `ScaleDenominator` at OGC's 0.28 mm
  pixel, which gives its resolution in metres per pixel (zoom 14 is
  1:34,124, or 9.55 m a pixel; zoom 15 is 1:17,062, or 4.78 m). ArcGIS Pro
  shows the same levels as 1:36,112 and 1:18,056, at its 96 DPI pixel.
- A client draws the finest tile matrix whose resolution is no finer than its
  view's, and enlarges its tiles until it reaches the next one. ArcGIS Pro at
  1:23,374 draws zoom 14.
- GetMap does the same with the request's resolution, the box's width in
  Web Mercator metres over its width in pixels: the finest zoom level no
  finer than that, so 1:23,374 draws zoom 14 too. A request less than 1%
  coarser than a level's resolution, such as one at its rounded scale, draws
  that level.

Symbols and text are therefore between 1 and 2 times their portrayed size,
as in a WMTS client. A request coarser than the minimum zoom draws nothing,
and the capabilities give the minimum zoom's scale as `MaxScaleDenominator`,
so clients hide the layer there; with `--overview` it draws the datasets'
coverage and names and the layer has no practical scale limit (see
[Overview below the minimum zoom](#overview-below-the-minimum-zoom)). It draws PNG or JPEG images up to 4096 pixels on
a side; set `TRANSPARENT=TRUE` for a PNG to overlay other layers.

**Printing.** A client exporting a layout at a resolution higher than the
screen's, such as ArcGIS Pro or QGIS, asks for more pixels for the same view
and says how many dots per inch they're for, with `DPI`, `MAP_RESOLUTION` or
`FORMAT_OPTIONS=dpi:N` (the first of these given counts; 24 to 1200, 96 by
default). GetMap then draws the 96 DPI map of the same view, sharper: the zoom
level, and so which features show at that scale (SCAMIN), comes from the
display scale, and symbols and text are scaled by DPI / 96, so they print at
the size they have on screen. When the server renders from datasets, it draws
the requested area directly at the print resolution rather than from the
tiles; a built tile set's tiles are resampled, so they print at the right size
but no sharper. Above 96 DPI, images may be up to 4096 × DPI / 96 pixels on a
side (at most 16,384) and 67 million pixels in all; ask for a larger print in
parts. Without these parameters GetMap is unchanged.

**GetFeatureInfo** answers from the datasets, as
[`identify`](#identify) does: the vector features at the clicked pixel, with
their attributes, and the coverage values there (S-102 depths, S-104 water
levels, S-111 currents, weather grids). Point and curve features within 5
pixels of the click (at 96 DPI; scaled with `DPI`) are matched. `FEATURE_COUNT` limits the features (1 by
default, as WMS defines it), and `TIME` picks the time step sampled. The
answer is in one of these formats (`INFO_FORMAT`):

| Format | Content |
|---|---|
| `text/html` | A table per feature with its attributes, and the coverage values. |
| `application/json`, `application/geo+json` | A GeoJSON FeatureCollection: a feature per vector feature and per coverage value, each a point at the clicked position, with what `identify --format json --attributes` reports as its properties. |
| `text/plain` | The same as `text/html`, as text. |

A built tile set has no datasets behind it, so its layer isn't queryable.

**GetLegendGraphic** draws the key of a style; see [Legends](#legends).

Requests in WMS 1.1.1 are answered too: their `SRS`, `X` and `Y` parameters,
and EPSG:4326 boxes in longitude, latitude order. In 1.3.0, EPSG:4326 boxes
are latitude first and CRS:84 boxes longitude first. A request the service
can't answer gets a WMS service exception report.

### Legends

When rendering datasets, `tiles serve` draws the key of each style as one
PNG image, for the legend GIS clients show next to the layer (ArcGIS Pro's
Contents pane, QGIS's layer tree). The rows are the ones the viewer's Legend
tab shows, from the same portrayal: a section per product (S-102 depth
shades and safety contour, S-104 water levels, S-111 speed bands, S-124
warnings, weather fields and so on) with its caption, and its group titles
when it has more than one. Each style draws its rows in its palette, on a
light sheet by day and a dark one at dusk and night, and with its
[mariner settings](#mariner-settings), so four shades or another safety
contour change the S-102 rows. A catalogue product with no legend of its own,
such as S-101, has no rows: the viewer lists the symbols drawn in its view,
and a server has no view.

The WMS capabilities give each style a `LegendURL` with the image's size, and
list the `sld:GetLegendGraphic` operation; the WMTS capabilities give each
style a `LegendURL` to the same image. The request is:

```text
wms?SERVICE=WMS&VERSION=1.3.0&REQUEST=GetLegendGraphic&LAYER=s100&STYLE=night&FORMAT=image/png
```

| Parameter | Meaning |
|---|---|
| `LAYER` | `s100`. Required. |
| `STYLE` | A style of the capabilities: a palette, or `{palette}-{hash}` of a registered settings set. The default style when left out. |
| `FORMAT` | `image/png`, the only format and the default. |
| `WIDTH`, `HEIGHT` | The size of each row's glyph in pixels, 1 to 256, as GeoServer reads them. 28 × 14 by default. |
| `DPI`, `MAP_RESOLUTION`, `FORMAT_OPTIONS=dpi:N` | The display resolution, as for GetMap: text and glyphs scale by DPI / 96. |

`SLD_VERSION` is accepted and ignored. The rows are those of the default time
step; they don't change with time. The size in the capabilities is the
default image's; for a registered set whose legend hasn't been drawn yet, it
is the default style's until it has. A built tile set has no legend, and
GetLegendGraphic answers a service exception.

The server runs until you press Ctrl+C or it receives SIGTERM.

## info

```text
s100 info <dataset> [options]
```

`info` prints the detected product specification and edition, and whether the
dataset can be rendered headlessly. For a dataset with positions, **Axis
order** says whether they're latitude first, were swapped back from longitude
first, or couldn't be checked; a swapped or inconsistent order is also
printed on stderr. [Check the axis order](reading-product-data.md#check-the-axis-order)
explains the check. For a time-series dataset it lists the
time steps with the indexes `render --time-step` takes. For a product with
display modes, such as S-411, it lists the values `render --display-mode`
takes. For S-104, a **Portrayal** row says "SoundCharts portrayal: S-104 Ed
2.0.0 defines no symbology", because what `render` draws for it is
[SoundCharts' own](../src/EncDotNet.S100.Datasets.S104/README.md#portrayal).
For an S-101 base cell, it applies the [update files](#s-101-updates) first.
For S-101, **Drawn with** names the bundled catalogue edition that draws the
chart and whether the chart was converted from an older edition; see
[Catalogue version](#catalogue-version).
For weather data, which isn't S-100, a **Notice** row says it isn't for
navigation. For a weather grid (GRIB2 or NetCDF), **Model** and **Run (UTC)**
give the model and its run, or say the steps are analyses when the file gives
no run; **Grid** and **Extent** give the grid's size, spacing and bounds, and
**Layers** the layers it can draw. A **Weather parameters** table then lists
each parameter with its level and step count, whether it's used, and if not,
why: for example a second swell partition, a parameter the weather table
doesn't have, or a GRIB2 message packed with CCSDS. The time steps are the
grid's valid times. For a CAP weather warning file (CAP XML, an Atom feed or
NWS GeoJSON), **Alerts** counts the alerts, their areas and the areas drawn,
and a **Warnings** table lists each alert area with its event, severity, when
it's in force (UTC) and how it's drawn (a polygon, a circle, or the NWS marine
zones it names), then any zone codes the marine zone layer doesn't have. Its
time steps are when warnings start and end, so `render --time-step` draws
what's in force then. For a WPC coded surface bulletin (`CODSUS`),
**Bulletin** says whether it's an analysis or a forecast, its resolution and
its WMO heading, **Issued by** and **Issued (UTC)** come from its header,
**Coverage** says it covers WPC's domain only, and a **Surface analyses**
table lists each valid time (one for an analysis, one per forecast time) with
its lead time and its counts of cold, warm, occluded and stationary fronts,
troughs, highs and lows. **Skipped codes** lists any feature codes it
doesn't know. For a tropical cyclone advisory (an NHC forecast zip,
such as `al092022_5day_020.zip`), **Storm**, **Advisory**, **Forecast** and
**Intensity** give the storm and its basin, the advisory number and issue time
(UTC), the forecast's span and the current wind, gusts, pressure and peak
forecast wind. **Cone**, **Wind radii** and **Past track** say what the
advisory holds; the wind radii and past track come from the `_fcst_` and
`_best_track` zips beside the forecast zip. A **Forecast points** table then
lists each point with its time, position, intensity, class and 34, 50 and
64 kt radii by quadrant. [Show wind and waves on the chart](weather.md) covers
the weather formats.

```bash
s100 info currents.h5
s100 info filter_gfswave.pl
s100 info alerts.atom
s100 info al092022_5day_020.zip
```

| Option | Default | Description |
|---|---|---|
| `--no-updates` | off | Reads an S-101 base cell without its update files. |
| `--catalogue-version <version>` | `latest` | Which bundled catalogue edition draws S-101 charts: `latest`, `match` or a bundled version such as `2.0.0`. See [Catalogue version](#catalogue-version). |
| `--debug` | off | Prints full stack traces on error, and [logs](#logs) at `debug`. |

## identify

```text
s100 identify <dataset> --lat <latitude> --lon <longitude> [options]
s100 identify --layer <dataset> [--layer <dataset> ...] --lat <latitude> --lon <longitude> [options]
s100 identify <exchange-set> --lat <latitude> --lon <longitude> [options]
s100 identify [<dataset>] --source <source> --lat <latitude> --lon <longitude> [options]
```

`identify` reports the vector features at a point and samples the coverage
datasets there, as a click on the map does in SoundCharts. It takes the same
three input forms as `render`. Features are ranked as an ECDIS ranks them:
points before curves before areas, and nearer before farther. Datasets that
can't be read are skipped with a warning on standard error.

Coverage samples come from every dataset that can be sampled: S-102,
S-104, S-111 and the GRIB2 and NetCDF weather grids. A weather grid's sample
lists each parameter at the nearest grid point and time step with its unit,
for example `wave.hs 2.52 m, wind.speed.kn 20.2 kn`. CAP warning areas are
reported as features of type `CapWarningArea`; `--attributes` adds their
event, severity, times and description. When the result includes weather
data, a not-for-navigation notice is printed first.

`identify` uses the same code as the MCP `identify_features` and `sample`
tools, so the results match.

`--source` also picks from a live data source, such as NDBC observations or
AIS targets, with or without datasets. Each source is started for the area
around the point and given `--source-timeout` for its first data; one with
nothing by then is left out with a warning on standard error rather than
failing the command, unless it was the only input. An unknown source or option
exits with code 2. A source that needs a key reads it from its environment
variable, such as `ENCDOTNET_AIS_STREAM_KEY`: a key is never accepted as a
`--source` option. [`sources`](#sources) lists them.

| Option | Default | Description |
|---|---|---|
| `--lat <latitude>` | required | Latitude in decimal degrees, WGS-84, from -90 to 90. |
| `--lon <longitude>` | required | Longitude in decimal degrees, WGS-84, from -180 to 180. |
| `--layer <path>` | none | Adds a dataset. Repeat it for each dataset. Can't be combined with the exchange-set form. |
| `--layers-from <file>` | none | Adds every dataset listed in a text file, as if each were given with `--layer`. See [Datasets from a list file](#datasets-from-a-list-file). |
| `--from`, `--exchange-set <path>` | none | Picks across every dataset in an exchange set. |
| `--only <specs>` | all | Exchange-set form only. Loads only these product specifications, comma-separated. |
| `--permit`, `--hardware-id-file`, `--user-permit-file`, `--manufacturer-key-file`, `--trust-root` | none | Open data-protected datasets. See [Protected exchange sets](#protected-exchange-sets). |
| `--radius <metres>` | `50` | Search distance for point and curve features, from 0 to 100,000. Area features must contain the point, so they ignore it. |
| `--source <source>` | none | Also picks from a live data source. Repeat it for each source. A source id, optionally followed by `:` and comma-separated `name=value` options, such as `nmea.weather:Input=udp:10110`. |
| `--source-timeout <seconds>` | `30` | How long to wait for each `--source`'s first data. |
| `--spec <spec>` | all | Reports only this product specification or format, for example `S-124` or `GRIB2`. |
| `--time <iso8601>` | first step | A UTC time for S-104, S-111, GRIB2 and NetCDF coverages. The nearest time step is sampled. Ignored for S-102. |
| `--max-results <n>` | `20` | Maximum features to report, from 1 to 200. |
| `--attributes` | off | Includes each feature's attributes. |
| `--format <format>` | `table` | `table` or `json`. |
| `--debug` | off | Prints full stack traces on error, and [logs](#logs) at `debug`. |

```bash
s100 identify warnings.gml --lat 51.085 --lon 1.30
s100 identify --layer enc.000 --layer bathy.h5 --lat 50.1 --lon -1.4
s100 identify --from exchange-set.zip --lat 50.1 --lon -1.4 --format json
s100 identify chart.000 --lat 50.1 --lon -1.4 --attributes
s100 identify --layer gfswave.grib2 --layer alerts.atom --lat 38.5 --lon -74.5 --time 2026-10-25T03:00Z
s100 identify chart.000 --source ndbc.realtime --lat 42.35 --lon -70.65
```

The JSON output is an object with `point`, `totalMatched`, `truncated`,
`features` (ranked), `samples` (one for each specification with a dataset
that covers the point), `notices` when the result includes weather data and,
when an input was skipped, `warnings`. A weather grid's sample `value` has
`kind` `fields`: a `fields` array of `name`, `quantity`, `unit` and `value`,
plus `sampleTime` and the grid point's `cellCentreLatitude` and
`cellCentreLongitude`.

## validate

```text
s100 validate <dataset-or-exchange-set> [options]
s100 validate <dataset> <dataset>... [options]
s100 validate --list-checks [--format json]
```

What `validate` checks depends on what you pass it. With
`--list-checks` and no dataset, it lists how much of each IHO check catalogue
the rule packs implement instead (see [List the implemented checks](#list-the-implemented-checks)).

**A dataset file** is checked against its product specification's rule pack.
Each finding has a rule id that traces to the specification (for example
`S127-R-2.1`) or to the IHO check it implements (`S158-101-101_1226` for an
S-101 cell, `S158-100-100_0199` for an S-102, S-104 or S-111 file, `S58-1504a`
for an S-57 cell), a severity, a message, and, where the rule can locate the
problem, a feature id or position. The severities, from most to least severe,
are `critical`, `error`, `warning` and `info`. The first three are the check
classes of IHO S-58 and S-158. The result depends only on the dataset,
not on palette or time step. A specification with no rule pack, such as S-401,
reports that no rules are available and exits with code `0`. That's different
from a dataset that was checked and passed.

An S-57 cell is checked against the IHO S-58 checks (rule ids `S58-<check>`)
on the cell itself. See [Bringing S-57 into the pipeline](s57-to-s101.md#validate-a-cell).

**Several dataset files** are each checked as above, and then against each other
with the IHO S-158:98 checks of datasets used together. For example, it reports
an S-102 surface on another vertical datum than the ENC under it, S-102 depths
on charted land, or two grids for the same water. All the findings are in one report. The **File**
column names every dataset a finding is about; in the JSON report, `datasetId` is
the one to look at first and `relatedDatasets` has the others. `datasets` lists
each file with its specification and edition, and whether it has a rule pack.
S-57 cells and data that isn't S-100 aren't compared. An exchange set or a
folder can't be mixed with other files.

**An exchange set** (a folder with `CATALOG.XML`, the `CATALOG.XML` file, or a
`.zip`) has each file's digital signature and checksum verified (S-100
Part 15). `validate` also finds the catalogue in an `S100_ROOT` folder inside
the folder or archive. The S-100 set is then checked against the IHO S-158:100
checks of S-100 Parts 15 and 17, whatever products it holds: the folders and
file names, the catalogue's metadata, support files, update numbers and dates,
signatures, and whether the catalogue agrees with the datasets. A set that
isn't signed, or has no `CATALOG.SIGN`, has critical findings and fails; to
accept that, suppress `S158-100-100_0268,S158-100-100_0275`.

An S-57 or S-63 exchange set (`CATALOG.031`) has its CRCs
verified. Its S-63 signatures aren't checked yet: each file shows
`SignatureNotChecked` rather than `NotSigned`, and the summary says the
signatures weren't checked. The S-57 set is then checked against IHO S-58 Ed
8.0.0: the §3.3 exchange-set checks (catalogue format, `ENC_ROOT` structure,
volume names, CRCs, text and picture files, update numbers, lexical levels,
agencies and limits) and the per-cell checks on every base cell with its
updates applied. A second table lists those findings, with the file each one
is about; in the JSON report they're under `validation`, in the same shape as a
single dataset's report. `--suppress` and `--strict` apply to them. The
S-101 cells of an S-100 exchange set are checked against IHO S-158:101 with
their updates, their catalogue metadata (bounding box, bounding polygons,
`updateNumber`) and the set's support files. The same second table, or
`validation` in the JSON report, lists both sets of findings. Other products'
datasets aren't checked against their own rule packs; validate them one at a time.

The datasets of an S-100 exchange set are also checked against each other
(S-158:98), as several files are. Five more checks read the catalogue:
coverages that overlap, support files that another product or edition uses,
support file formats, and the producer code and role in the data server's
certificate. A set that passes the other checks can fail these. To leave them
out, use `--suppress "S158-98-*"`.

Under the findings, **Not checked** lists the S-158:98 checks that couldn't be
made, with the reason and the files: an ENC with no `SoundingDatum`, for
example, or a dataset that is encrypted. The JSON report has them in
`notChecked` (`ruleId`, `reason` and `datasetIds`). They don't affect the exit
code, and `--suppress` applies to them.

An S-101 cell validated on its own is checked with its update files (unless
`--no-updates`), so the S-158:101 update checks run: update numbers against
file extensions, reference dates, the ISO 8211 update fields and the order of
records.

| Option | Default | Description |
|---|---|---|
| `--format <format>` | `text` | `text` prints a table. `json` prints a report for scripts and CI. |
| `--list-checks` | off | Lists each IHO check catalogue's implemented and live checks instead of validating. Takes no dataset. |
| `-o`, `--output <path>` | standard output | Writes the report to a file instead, in the `--format` you chose. See below. |
| `--suppress <patterns>` | none | Drops findings whose rule id matches, comma-separated, for example `--suppress S158-101-101_1251,S158-100-100_0030` or `--suppress "S158-100-*"`. |
| `--strict` | off | Fails on warnings as well as critical and error findings. For an exchange set, also fails unsigned files, files without a checksum, and signatures from a signer that isn't verified. |
| `--trust-root <path>` | none | Trusts a Scheme Administrator root certificate, a DER or PEM file, when verifying an S-100 exchange set. Repeat it to trust several. See below. |
| `--permit`, `--hardware-id-file`, `--user-permit-file`, `--manufacturer-key-file` | none | Open data-protected datasets, to verify and check them unencrypted. See [Protected exchange sets](#protected-exchange-sets). |
| `--no-updates` | off | Validates an S-101 base cell without its update files. See [S-101 updates](#s-101-updates). |
| `--catalogue-version <version>` | `latest` | Which bundled catalogue edition draws S-101 charts: `latest`, `match` or a bundled version such as `2.0.0`. See [Catalogue version](#catalogue-version). |
| `--debug` | off | Prints full stack traces on error, and [logs](#logs) at `debug`. |

```bash
s100 validate warnings.gml
s100 validate route.gml --strict
s100 validate currents.h5 --format json
s100 validate chart.000 --suppress S158-101-101_1251,S158-100-100_0030
s100 validate chart.000 --suppress "S158-100-*"
s100 validate chart.000 depths.h5 waterlevels.h5
s100 validate exchange-set/CATALOG.XML
s100 validate exchange-set.zip --format json
s100 validate exchange-set.zip --format json --output reports/validation.json
s100 validate s57-set/CATALOG.031
s100 validate exchange-set --trust-root iho-sa.crt --strict
s100 validate --list-checks
```

A signature counts as verified only when its signer chains to a root you pass
with `--trust-root`. `validate` never uses the operating system's certificate
store, and it trusts no root for signatures unless you pass one. Get the root from its Scheme
Administrator, not from the exchange set, and check its SHA-256 fingerprint
against the one the Scheme Administrator publishes. A file that isn't a
certificate, or holds a certificate that isn't a certificate authority, stops
`validate` with an error.

A signature that matches the file but whose signer doesn't chain to a trusted
root shows as `SignatureValidUntrusted`, and the summary reads "Signer not
verified" rather than "Verified". The JSON report's `hasUnverifiedSigners` is
`true`. With `--strict`, such a signature fails. `--trust-root` doesn't apply
to S-57 exchange sets, whose signatures aren't checked yet.

With `--output`, the report goes to the file and nothing goes to standard
output. The file holds what standard output would have: the text table, or the
JSON report, including the JSON error report (`error` and `message`) when the
dataset can't be read or recognised, so the file exists whenever `validate`
runs. Missing parent folders are created and an existing file is overwritten.
A text report has no colours and wraps at 80 columns. Standard error gets a
`Wrote validation report to <path>` line, and the exit code is the same as
without `--output`. If the file can't be created, `validate` prints the reason
to standard error and exits with code `1`.

`--suppress` patterns match rule ids without regard to case. `*` matches any
run of characters and is the only wildcard, so a pattern without `*` matches
one rule id exactly. Use it to mute a known class of finding, such as a
feature catalogue version mismatch, so the remaining findings stand out.
Suppressed findings are left out of the report and the exit code, and the
summary line says how many were suppressed.

`validate` exits with code `0` when no critical or error findings remain.
Warnings and information findings are reported but don't fail unless you pass
`--strict`. Failing findings exit with code `6`.

Some findings are *expected*: a standard says they will occur and can be
ignored. For example, S-65 Annex C tells producers to ignore some S-58
Check 2000 errors in S-57 cells converted from S-101. An expected finding
names that clause in its **Expected by** column (`expectedBy` in JSON). It's
counted as expected rather than by its severity, and it never fails
`validate`, even with `--strict`. The summary line counts critical, error,
warning, info and expected findings, and the JSON report gives the same counts
in `counts`.

### List the implemented checks

`s100 validate --list-checks` reads no dataset. For each rule pack that
follows a published IHO check catalogue, it prints how many of the
catalogue's live checks the pack implements, by class:

```text
╭────────────────────┬─────────────────────────────┬───────────┬───────────┬───────────┬───────────╮
│ Catalogue          │ Rule pack                   │  Critical │     Error │   Warning │       All │
├────────────────────┼─────────────────────────────┼───────────┼───────────┼───────────┼───────────┤
│ S-58 Ed 8.0.0      │ S58Rules                    │ 141 / 143 │ 296 / 296 │ 113 / 113 │ 550 / 552 │
│ S-158:101 Ed 1.1.0 │ S101DatasetRules            │   71 / 71 │ 214 / 214 │ 106 / 106 │ 391 / 391 │
│ S-158:100 Ed 1.0.0 │ S158Part100Rules            │  69 / 127 │    0 / 18 │     0 / 6 │  69 / 151 │
│ S-158:100 Ed 1.0.0 │ S158Part100GmlRules         │   13 / 14 │     5 / 5 │     4 / 4 │   22 / 23 │
│ S-158:100 Ed 1.0.0 │ S158Part100Hdf5Rules        │   44 / 45 │    5 / 10 │   11 / 11 │   60 / 66 │
│ S-158:100 Ed 1.0.0 │ S158Part100ExchangeSetRules │   17 / 19 │   40 / 48 │     2 / 2 │   59 / 69 │
│ S-158:98 Ed 1.0.0  │ S158Part98Rules             │     4 / 4 │     7 / 7 │     6 / 7 │   17 / 18 │
╰────────────────────┴─────────────────────────────┴───────────┴───────────┴───────────┴───────────╯
Implemented / live checks of each class in the catalogue.
Not implemented in S-58: 1518a, 1518b
Not implemented in S-158:100 (S158Part100Rules): 82 checks (--format json lists them)
Not implemented in S-158:100 (S158Part100GmlRules): 100_0164
Not implemented in S-158:100 (S158Part100Hdf5Rules): 100_0186, 100_0187, 100_0192, 100_0193, 100_0194, 100_0235
Not implemented in S-158:100 (S158Part100ExchangeSetRules): 100_0256, 100_0257, 100_0264, 100_0265, 100_0282, 100_0285, 100_0290, 100_0291, 100_0296, 100_0299
Not implemented in S-158:98: 98_7006
```

The S-58 row counts every S-58 pack: the per-cell checks, the exchange-set
checks and the update and encoding checks. S-158:100 has a row for each pack:
`S158Part100Rules` counts the checks S-158:101 §5 applies to an S-101 dataset,
`S158Part100GmlRules` those of Part 10b, which every GML product's pack runs,
`S158Part100Hdf5Rules` those of Part 10c, for S-102, S-104 and S-111 files, and
`S158Part100ExchangeSetRules` those of Parts 15 and 17, which apply to every
exchange set. S-158:98 has one row for the checks between datasets and those of
the exchange catalogue. A check another rule already reports counts as
implemented. With `--format json` the report is a `catalogues`
array with each catalogue's `standard`, `edition`, `rulePack`,
`implemented`, `total`, `classes` (`severity`, `implemented`, `total`) and
the ids in `notImplemented`. The counts come from the catalogue tables
generated from the IHO documents. `--output` writes the list to a file, and
the command exits with code `0`.

## route check

```text
s100 route check <route> <datasets>... [options]
```

`route check` checks a route against datasets, as **Check route** does in
SoundCharts. The route is an RTZ file (IEC 61174 Annex S, versions 1.0, 1.1
and 1.2) or an S-421 GML dataset. The datasets are any mix of dataset files,
one exchange set (a folder with `CATALOG.XML`, the `CATALOG.XML` file, or a
`.zip`) and one folder of datasets. A route file among the datasets is
skipped.

It reads the route into a `PassagePlan` and runs a `RouteChecker` from
`EncDotNet.S100.Navigation`, with every check:

- **chart**: land, drying ground, chart coverage, and, with the safety
  contour and depth, depth areas, S-102 shoals, soundings and charted dangers.
- **areas**: regulated and S-122 protected areas.
- **warnings**: S-124 navigational warnings.
- **clearance**: the under-keel clearance, when every leg has a draft, from
  the file or `--draft`. Charted depth comes from S-102, or S-101 where
  there's no S-102, and water level from S-104 at each point's ETA.

[Route checks and under-keel clearance](route-checks.md) explains every
finding, its thresholds and confidence. The MCP `check_route` tool and
SoundCharts run the same checker, so the verdict, findings, codes and ids
match. The results aren't for navigation.

The route's values come from the file: each leg's cross-track limits, draft
and static UKC, and the speeds and departure of its planning schedule. RTZ and
S-421 have no squat. These options replace the file's value on every leg:

| Option | Default | Description |
|---|---|---|
| `--draft <metres>` | the file's | Draft for every leg. With a draft on every leg, the UKC check runs; each leg's dangers are also judged against its draft + squat + required UKC. |
| `--squat <metres>` | `0` | Squat allowance. With `--block-coefficient`, used only on legs without a speed. |
| `--block-coefficient <cb>` | none | Block coefficient (greater than 0, at most 1). Estimates each leg's squat from its speed with Barrass's formula, `Cb × V² / 100` m (V in knots), instead of `--squat`. The speed is over the ground, so the estimate is approximate in a current. |
| `--confined` | off | With `--block-coefficient`: the route runs in a confined channel, so the estimate is doubled (`Cb × V² / 50` m). |
| `--speed <knots>` | the file's | Speed over ground. Speeds give the ETAs that warnings, seasonal areas and S-104 water levels are judged at. |
| `--departure <iso8601>` | the file's, else now | Departure time. A time without an offset is UTC. |
| `--required-ukc <metres>` | the file's | Required under-keel clearance. |
| `--air-draft <metres>` | none | Air draft. With `--air-gap` it is the S-101 2.1.0 Safety Height: a bridge span whose charted vertical clearance is at or below their sum is a Must review `route_check.overhead_on_route` finding. Without an air draft every span on the track is a Check finding. See [Bridge spans and air draft](route-checks.md#bridge-spans-and-air-draft). |
| `--air-gap <metres>` | `0` | Clearance to keep above the air draft. |
| `--corridor <metres>` | each leg's limits | The corridor's half-width: how far it reaches to port, and to starboard, of the track. A side without a limit uses 50 m. |

Other options:

| Option | Default | Description |
|---|---|---|
| `--safety-contour <metres>` | `30` | Safety contour, as the mariner setting. |
| `--safety-depth <metres>` | `30` | Safety depth, for charted dangers and soundings. |
| `--max-wind <knots>` | the file's | Wind limit for the weather check: stretches where a loaded GRIB2 or NetCDF forecast has a higher 10 m wind at the ETA are Check findings. Replaces an RTZ route's `vesselMaxWind`. |
| `--max-wave <metres>` | the file's | Significant wave height limit for the weather check. Replaces an RTZ route's `vesselMaxWave`. |
| `--cyclone-radius <knots>` | `34` | Tropical cyclones (loaded NHC advisories): the outermost wind radius tested, 34, 50 or 64 kt. The cone is always tested. |
| `--cyclone-must-review <knots>` | `50` | The weakest radius whose findings are Must review: 64, 50, 34 or `never`. Weaker radii and the cone are Check. |
| `--no-cyclone-cpa` | off | Doesn't report the route's closest approach to each storm. |
| `--window` | off | Also sweeps departures across the S-104 time range to find the departure window (needs a draft), and across the forecast for the weather check (needs a wind or wave limit). |
| `--tide-predictions <file>` | off | A tide station list (the `tide-stations` file, `.json` or `.json.gz`) to predict water level from where no S-104 covers. A station reaches 10 km through the loaded charts' water. Predictions are the astronomical tide only, not a forecast: the text output names the stations and says so. |
| `--only <specs>` | all | Exchange set or folder only. Loads only these product specifications, comma-separated. |
| `--permit`, `--hardware-id-file`, `--user-permit-file`, `--manufacturer-key-file`, `--trust-root` | none | Open data-protected datasets. See [Protected exchange sets](#protected-exchange-sets). |
| `--fail-on <level>` | `must-review` | When to exit with code `7`: `must-review`, `check` or `never`. See [Exit codes for CI](#exit-codes-for-ci). |
| `--format <format>` | `text` | `text` or `json`. |
| `--debug` | off | Prints full stack traces on error, and [logs](#logs) at `debug`. |

The default safety contour and depth are the S-101 portrayal defaults, which
flag most coastal water. Set them to the vessel's values.

```bash
s100 route check route.rtz exchange-set/ --safety-contour 10 --safety-depth 10
s100 route check route.gml enc.000 bathy.h5 tides.h5 warnings.gml --draft 7 --required-ukc 1
s100 route check route.rtz exchange-set/ --air-draft 32 --air-gap 2
s100 route check route.rtz exchange-set.zip --corridor 100 --fail-on check
s100 route check route.gml exchange-set/ --departure 2026-03-01T06:00Z --speed 8 --window --format json
s100 route check route.rtz enc.000 gfs.t06z.pgrb2.0p25 gfswave.t06z.grib2 --max-wind 25 --max-wave 3
s100 route check route.rtz enc.000 al142026_5day_017.zip --cyclone-radius 50 --cyclone-must-review 64
s100 route check route.rtz enc/ bathy.h5 --draft 7 --tide-predictions tide-stations.json.gz
```

The text output gives the verdict, the checks that didn't run in full, the
findings by group, then the clearance verdict and its minimum, and the weather
verdict with the highest wind and waves and, for each tropical cyclone near
the route, the strongest radius it meets and its closest approach. The JSON output
is an object with:

- `route`: the `file`, `format` (`rtz` or `s421`), `version`, `routeId`
  (S-421 only), `name`, number of `waypoints` and the `departure` used.
- `settings`: the safety contour and depth, and any options that replaced
  the file's values.
- `check`: the report as the MCP `check_route` tool returns it: the
  `verdict`, each check's status (`checks`), the `findings` with their
  `details`, the `summary`, each leg's corridor, the `clearance` (null when
  the clearance check was skipped; `checks` says why), the `datasets` read
  and the `disclaimer`. See [Check a route](mcp-server.md#check-a-route).
- `loadWarnings`: datasets that couldn't be loaded, when there are any.

### Exit codes for CI

`route check` exits with code `0` when the verdict doesn't reach `--fail-on`,
and with code `7` when it does:

| `--fail-on` | Exits with `7` when the verdict is |
|---|---|
| `must-review` | `must_review` (a Must review finding, or the clearance is below your UKC setting) or `water_level_ends_before_arrival`. |
| `check` | Anything but `clear`: also Check findings, and a tight or incomplete clearance. |
| `never` | Never. |

A route file that can't be read, or datasets that can't be loaded, exit with
code `2`.

## fleet status

```text
s100 fleet status --fleet <file> --source <source> [options]
```

`fleet status` listens to AIS and reports every vessel of a fleet, heard or
not: whether it's live, its position, speed and course, and the MMSI its IMO
number has.

| Option | Default | Description |
|---|---|---|
| `--fleet <file>` | required | The fleet: a JSON fleet file, or a CSV table of vessels. See [Fleet files](#fleet-files). |
| `--source <source>` | required | The AIS source. Repeat it for several. See below. |
| `--wait <seconds>` | `30` | How long to listen, at most 3600. It ends sooner once every vessel is live. A vessel at anchor reports only every 3 minutes. |
| `--compliance` | off | Evaluate active chart-driven compliance violations (TSS lanes, separation zones, speed limits, restricted areas, MPAs, S-124 warnings) for the fleet against the charts given with `--charts` / `--dataset`. |
| `-d`, `--dataset`, `--charts <path>` | none | With `--compliance`: dataset files, an exchange set, or a folder of S-101/S-122/S-124 charts (repeatable). |
| `--only <specs>` | all | With `--compliance` on exchange sets and folders: load only these product specifications, comma-separated (e.g. `S101,S122,S124`). |
| `--permit`, `--hardware-id-file`, `--user-permit-file`, `--manufacturer-key-file`, `--trust-root` | none | With `--compliance`: open data-protected datasets. See [Protected exchange sets](#protected-exchange-sets). |
| `--format <format>` | `table` | `table` or `json`. The JSON is what the MCP tool [`get_fleet_status`](mcp-server.md#fleet-tools) returns, with an added `compliance` object when `--compliance` is passed. |
| `--debug` | off | Prints a full stack trace on error, and [logs](#logs) at `debug`. |

`--source` takes:

- `ais.openwaters` or `ais.aisstream`: an online feed. It's asked only for the
  fleet's MMSIs, wherever the vessels are, so it can't find a vessel whose MMSI
  isn't known. `ais.aisstream` needs a key in `ENCDOTNET_AIS_STREAM_KEY`.
- `ais.aisstream:NmeaInput=<input>`: an AIS receiver, as `udp:<port>` or
  `tcp://<host>:<port>`, or the path of an NMEA recording. It hears every
  vessel, so a vessel's static data gives its IMO number an MMSI. A recording
  is replayed as if it were received now, at the pace it was recorded.

A vessel is `live`, `stale` (late reporting), `silent` (heard, then not) or
`unheard`. Each run starts afresh, so a vessel out of coverage is `unheard`.

```bash
s100 fleet status --fleet fleet.json --source ais.openwaters
s100 fleet status --fleet fleet.csv --source ais.aisstream:NmeaInput=udp:10110 --wait 60 --format json
s100 fleet status --fleet fleet.json --source ais.aisstream:NmeaInput=track.nmea --compliance --charts charts/ --format json
```

When `--compliance` is given, `fleet status` extracts compliance zones from the
provided S-101, S-122 and S-124 datasets and evaluates each live fleet vessel
against enabled COLREGs, speed-limit, restriction, dimension-limit and
navigational-warning rules immediately (zero raise dwell for one-shot CLI
snapshots). In `table` output, active violations appear in a **Compliance**
section below the fleet table; in `json` output, they appear under the
`compliance` field matching the MCP `get_compliance_violations` payload.

The command exits with code `0` whatever the vessels' status, and with code `2`
when the fleet file or the source can't be used.

### Fleet files

A JSON fleet file holds one or more fleets, as SoundCharts exports them. A CSV
file holds one fleet, named after the file, with a header row and a vessel per
line. Each vessel needs an IMO number, an MMSI or both; the other columns can be
empty:

```text
imo,mmsi,name,callSign,lengthM,beamM,draftM,squatM,requiredUkcM,airDraftM,requiredAirGapM,maxWindKn,maxWaveM,notes
9074729,366100100,MV AURORA,,180,30,9.5,,1,,,35,4,
```

## fleet check

```text
s100 fleet check --fleet <file> --routes <folder> --charts <path> [options]
```

`fleet check` checks what lies ahead of each vessel of a fleet on its route:
restricted and protected areas, S-124 warnings, under-keel clearance, and
weather against the vessel's limits. It doesn't check land, depth contours or
charted dangers; use [`route check`](#route-check) for those. The results aren't
for navigation.

| Option | Default | Description |
|---|---|---|
| `--fleet <file>` | required | The fleet. See [Fleet files](#fleet-files). A vessel's draft, clearances and weather limits are used where its route has none. |
| `--routes <folder>` | required | A folder of RTZ and S-421 files, searched with its subfolders. Each is for the vessel it names by IMO number, else by MMSI. |
| `--charts <path>` | required | The data to check against, repeated for each: dataset files, one exchange set and one folder of datasets. Weather files and warnings count too. |
| `--only <specs>` | all | Exchange set or folder only. Loads only these product specifications, comma-separated. |
| `--permit`, `--hardware-id-file`, `--user-permit-file`, `--manufacturer-key-file`, `--trust-root` | none | Open data-protected datasets. See [Protected exchange sets](#protected-exchange-sets). |
| `--source <source>` | none | An AIS source for the vessels' positions, as for [`fleet status`](#fleet-status). |
| `--wait <seconds>` | `30` | With `--source`, how long to listen. |
| `--fail-on <level>` | `must-review` | When to exit with code `7`, by the worst verdict. See [Exit codes for CI](#exit-codes-for-ci). |
| `--format <format>` | `markdown` | `markdown` or `json`. The JSON is what the MCP tool [`check_fleet_risks`](mcp-server.md#fleet-tools) returns. |
| `--debug` | off | Prints a full stack trace on error, and [logs](#logs) at `debug`. |

Without `--source`, each vessel's whole route is checked from its departure.
With it, a vessel that is heard is checked from its position, now and at its
present speed; one that isn't heard is checked as without it. The output says
which was used.

When several routes name a vessel, the last to have departed is used, or the
next to depart when none has. The files that aren't used are named on standard
error, with the reason.

```bash
s100 fleet check --fleet fleet.json --routes routes/ --charts exchange-set/
s100 fleet check --fleet fleet.json --routes routes/ --charts exchange-set/ --charts wind.grib2 --source ais.openwaters --format json
```

The command exits with code `1` when a vessel's check fails, and with code `2`
when an input can't be read or no route is for a vessel of the fleet.

## tides stations

```text
s100 tides stations --near <lat,lon> [options]
```

`tides stations` lists the tide stations within a radius of a point, nearest
first, from the offline station catalogue. Each station has its id, name and
kind: **harmonic** stations are predicted from their own harmonic
constituents, and **subordinate** stations from a reference station with time
and height differences. The table shows a harmonic station's datums as heights
above MLLW. A line under the table gives the catalogue's provider and age, and
says when it's over 12 months old.

| Option | Default | Description |
|---|---|---|
| `--near <lat,lon>` | required | The point, latitude first, in decimal degrees: `--near 47.6,-122.34`. |
| `--radius <distance>` | `50` (km) | How far to look: kilometres, or with a unit (`20km`, `10nm`, `5000m`). |
| `--limit <n>` | `10` | The most stations to list, 1 to 500. |
| `--format <format>` | `table` | `table`, `csv` or `json`. JSON is the `list_stations` (kind `tide`) MCP result, with each station's datums, predictable datums and a subordinate station's offsets. |
| `--catalogue <file>` | the offline cache | A tide-stations JSON file (`.json`, or `.json.gz` for gzip). |

```bash
s100 tides stations --near 47.6,-122.34
s100 tides stations --near 47.6,-122.34 --radius 20nm --limit 5 --format json
```

```text
╭─────────┬───────────────┬─────────────┬───────────┬──────────┬───────────────╮
│ Id      │ Name          │ Kind        │ Reference │ Distance │ Datums (m     │
│         │               │             │           │          │ above MLLW)   │
├─────────┼───────────────┼─────────────┼───────────┼──────────┼───────────────┤
│ 9447130 │ SEATTLE       │ harmonic    │ —         │   0.3 km │ MHHW 3.46 MSL │
│         │ (Madison      │             │           │          │ 2.02 LAT      │
│         │ St.), Elliott │             │           │          │ -1.31         │
│         │ Bay           │             │           │          │               │
│ 9446486 │ Tacoma        │ subordinate │ 9447130   │  39.9 km │ MLLW only     │
│         │ Narrows       │             │           │          │               │
│         │ Bridge        │             │           │          │               │
╰─────────┴───────────────┴─────────────┴───────────┴──────────┴───────────────╯
Stations: NOAA CO-OPS, retrieved 2026-11-11 (0 days ago), 3502 stations.
```

## tides predict

```text
s100 tides predict <station> [options]
s100 tides predict --near <lat,lon> [options]
```

`tides predict` predicts the astronomical tide at a station from the offline
catalogue. Name the station by id (`9447130`) or name (`Seattle`; a unique
part of a name will do), or use `--near` for the nearest station within
`--radius` that can be predicted on the datum. It prints heights in metres
above the datum at each step, or with `--highs-lows` the high and low waters,
with a note that the values are predicted.

A prediction is astronomical: it leaves out wind, pressure and river flow,
which can move the water 0.5 m or more. It isn't a forecast, isn't S-104, and
isn't for navigation. The engine is
[`EncDotNet.S100.Tides`](../src/EncDotNet.S100.Tides/README.md) and the
catalogue is
[`EncDotNet.S100.Tides.Stations`](../src/EncDotNet.S100.Tides.Stations/README.md).

| Option | Default | Description |
|---|---|---|
| `--near <lat,lon>` | none | Predict at the nearest station to this point instead of a named one. |
| `--radius <distance>` | `10` (km) | With `--near`, how far away the station may be: kilometres, or with a unit (`20km`, `10nm`, `5000m`). |
| `--from <time>` | now, rounded down to the step | The first time: ISO 8601 (`2026-11-18T12:00`, `2026-11-18T20:00Z`) or a date. Without an offset, it's in this computer's time zone. |
| `--to <time>` | 24 hours after `--from` | The last time, like `--from`. At most 366 days after it. |
| `--step <step>` | `30` (minutes) | The time between heights: minutes, or with a unit (`10m`, `1h`, `90s`). |
| `--highs-lows` | off | Lists the high and low waters instead of heights at each step. |
| `--datum <datum>` | `MLLW` | `MLLW`, `MLW`, `MSL`, `MHW`, `MHHW`, `LAT` or `HAT`. A harmonic station can use any datum NOAA gives it; a subordinate station is MLLW only. |
| `--utc` | off | Reads and prints times in UTC rather than this computer's time zone. |
| `--format <format>` | `table` | `table`, `csv`, `json` or `s104`. JSON is the `predict` (kind `tide`) MCP result, with times in UTC. |
| `-o`, `--output <file>` | `104ZZ01<station>.h5` | With `--format s104`, the file to write. |
| `--catalogue <file>` | the offline cache | A tide-stations JSON file. |

```bash
s100 tides predict 9447130
s100 tides predict Seattle --from 2026-11-18T12:00 --to 2026-11-18T18:00 --step 10m
s100 tides predict 9447130 --highs-lows --from 2026-11-18 --to 2026-11-25
s100 tides predict --near 47.27,-122.55 --format csv
```

```text
SEATTLE (Madison St.), Elliott Bay 9447130, harmonic, predicted on MLLW
╭─────────────────────────┬──────────┬──────────────────────────╮
│ Time                    │ High/low │ Predicted (m above MLLW) │
├─────────────────────────┼──────────┼──────────────────────────┤
│ 2026-11-18 04:35 -08:00 │ Low      │                     0.80 │
│ 2026-11-18 11:55 -08:00 │ High     │                     3.42 │
│ 2026-11-18 18:55 -08:00 │ Low      │                     1.41 │
╰─────────────────────────┴──────────┴──────────────────────────╯
Astronomical tide only, not a forecast. Weather and river flow can move the
water 0.5 m or more. Not for navigation.
Stations: NOAA CO-OPS, retrieved 2026-11-11 (7 days ago).
```

CSV has a header row (`time,predicted_m_above_mllw`, or
`time,kind,predicted_m_above_mllw` with `--highs-lows`) and ISO 8601 times
with their offset. The station and the note go to standard error.

### Write an S-104 dataset

`--format s104` writes the series as an S-104 Edition 2.0.0 dataset with one
station (data coding format 8), which SoundCharts and the other `s100`
commands open like any S-104 file:

```bash
s100 tides predict 9447130 --from 2026-11-18 --to 2026-11-25 --step 6m --format s104 -o seattle.h5
```

The dataset says it's a prediction: its producer code is `ZZ01`, which no
real producer has, its data dynamicity is astronomical prediction, and its
method text names the station and says it's not an official product. The
step must be a whole number of seconds up to 65,535 (18 h 12 min), and the
datum must have an S-100 code (all the datums above do). The file is written
with PureHDF, whose writer doesn't work in a NativeAOT build; the `s100`
release builds aren't NativeAOT.

## tides currents stations

```text
s100 tides currents stations --near <lat,lon> [options]
```

`tides currents stations` lists the tidal current stations within a radius of
a point, nearest first, from the offline station catalogue. NOAA lists each
depth bin at a station as its own station, such as `PUG1701_33`, so one place
can appear several times. Each station has its id, name, kind (**harmonic**,
or **subordinate** with a reference station), depth below the surface, and
the directions the flood and ebb set toward, in degrees true. A line under
the table gives the catalogue's provider and age.

| Option | Default | Description |
|---|---|---|
| `--near <lat,lon>` | required | The point, latitude first, in decimal degrees: `--near 48.406,-122.643`. |
| `--radius <distance>` | `50` (km) | How far to look: kilometres, or with a unit (`20km`, `10nm`, `5000m`). |
| `--limit <n>` | `10` | The most stations to list, 1 to 500. Each depth bin counts as one. |
| `--format <format>` | `table` | `table`, `csv` or `json`. JSON is the `list_stations` (kind `current`) MCP result, with a subordinate station's time differences and speed ratios. |
| `--catalogue <file>` | the offline cache | A tide-stations JSON file (`.json`, or `.json.gz` for gzip). |

```bash
s100 tides currents stations --near 48.406,-122.643
s100 tides currents stations --near 37.82,-122.46 --radius 5nm --format json
```

A catalogue downloaded before current stations were added lists none: run
[`tides update`](#tides-update) again.

## tides currents predict

```text
s100 tides currents predict <station> [options]
s100 tides currents predict --near <lat,lon> [options]
```

`tides currents predict` predicts the astronomical tidal current at a current
station from the offline catalogue. Name the station by id (`PUG1701_33`),
by NOAA's id without its depth bin (`PUG1701`) or by name (`Deception Pass`);
the last two take the shallowest bin. Or use `--near` for the nearest station
within `--radius`. It prints the speed in knots, the direction the current
sets toward and whether it floods or ebbs at each step, or with `--events`
the slack waters and the maximum and minimum floods and ebbs.

A prediction is astronomical: wind and river flow change real currents, and
the strongest stream in a pass can be away from the station. It isn't a
forecast, isn't S-111, and isn't for navigation. The engine is
[`EncDotNet.S100.Tides`](../src/EncDotNet.S100.Tides/README.md#predict-tidal-currents).

| Option | Default | Description |
|---|---|---|
| `--near <lat,lon>` | none | Predict at the nearest station to this point instead of a named one. |
| `--radius <distance>` | `10` (km) | With `--near`, how far away the station may be. |
| `--from <time>` | now, rounded down to the step | The first time: ISO 8601 or a date. Without an offset, it's in this computer's time zone. |
| `--to <time>` | 24 hours after `--from` | The last time, like `--from`. At most 366 days after it. |
| `--step <step>` | `30` (minutes) | The time between values: minutes, or with a unit (`10m`, `1h`, `90s`). |
| `--events` | off | Lists the slacks and maximum and minimum floods and ebbs instead of values at each step. |
| `--utc` | off | Reads and prints times in UTC rather than this computer's time zone. |
| `--format <format>` | `table` | `table`, `csv`, `json` or `s111`. JSON is the `predict` (kind `current`) MCP result, with times in UTC. |
| `-o`, `--output <file>` | `111ZZ01<station>.h5` | With `--format s111`, the file to write. |
| `--catalogue <file>` | the offline cache | A tide-stations JSON file. |

```bash
s100 tides currents predict PUG1701_33
s100 tides currents predict "Deception Pass" --events --from 2026-11-18 --to 2026-11-19
s100 tides currents predict --near 37.82,-122.46 --step 10m --format csv
```

```text
Deception Pass (Narrows) PUG1701_33, harmonic, 5.5 m below the surface, flood
108°, ebb 277°
╭─────────────────────────┬─────────────────────┬────────────────┬───────────╮
│ Time                    │ Event               │ Predicted (kn) │ Direction │
├─────────────────────────┼─────────────────────┼────────────────┼───────────┤
│ 2026-11-18 09:44 -08:00 │ Slack, ebb begins   │            0.0 │         — │
│ 2026-11-18 12:42 -08:00 │ Max ebb             │            5.5 │      277° │
│ 2026-11-18 17:00 -08:00 │ Slack, flood begins │            0.0 │         — │
╰─────────────────────────┴─────────────────────┴────────────────┴───────────╯
Astronomical tidal current only, not a forecast. Wind and river flow change real
currents, and the strongest stream in a pass can be away from the station. Not
for navigation.
Stations: NOAA CO-OPS, retrieved 2026-11-11 (7 days ago).
```

CSV has a header row (`time,predicted_speed_kn,direction_deg_true,phase`, or
`time,event,predicted_speed_kn,direction_deg_true` with `--events`) and ISO
8601 times with their offset. At slack the direction is empty. The station and
the note go to standard error. A rotary station gives its direction at each
maximum and minimum as well.

### Write an S-111 dataset

`--format s111` writes the series as an S-111 Edition 2.0.0 dataset with one
station (data coding format 8), which SoundCharts and the other `s100`
commands open like any S-111 file:

```bash
s100 tides currents predict PUG1701_33 --from 2026-11-18 --to 2026-11-25 --step 10m --format s111 -o deception-pass.h5
```

The dataset says it's a prediction: its producer code is `ZZ01`, which no
real producer has, its type of current data is astronomical prediction, and
its method text names the station and says it's not an official product. The
station's depth is written as `surfaceCurrentDepth`. The step must be a whole
number of seconds up to 65,535 (18 h 12 min). As for S-104, the file is
written with PureHDF, which doesn't work in a NativeAOT build.

## tides update

```text
s100 tides update [--check] [--from <source>] [--catalogue <file>]
```

`tides update` downloads NOAA CO-OPS's tide and tidal current stations, with
their harmonic constituents, datums and subordinate-station offsets, into the
offline catalogue. The other `tides` commands and `s100 mcp serve` read the
catalogue with no network. SoundCharts reads its own station list; pass its
path with `--catalogue` to fill it.

By default it downloads the catalogue as one file of about 1.2 MB from the
EncDotNet.S100 mirror, which takes a few seconds. A scheduled workflow
refreshes the mirror from NOAA every week. The catalogue's provider and
retrieval date are still NOAA's. If the mirror doesn't answer, or its file is
damaged or in a newer format than this version of `s100` reads, the command
says so and downloads from NOAA instead.

`--from` chooses the source, with no fallback:

- `mirror` downloads from the EncDotNet.S100 mirror only.
- `noaa` reads NOAA's metadata API: about 3,400 requests at a pace the API
  accepts, so it takes about 10 minutes.
- A URL downloads from another mirror: the address of its
  `tide-stations.manifest.json` (see [`tides publish`](#tides-publish)).

`s100` ships a copy of the catalogue, taken from the mirror when it was
built. The `tides` commands and `s100 mcp serve` use it when there's no
catalogue yet, or when the one there was retrieved earlier, so they work on
first use with no network; run `tides update` for anything newer. A
catalogue given with `--catalogue` is never replaced.

The catalogue is `noaa-tide-stations.json.gz` in an `EncDotNet.S100/Tides`
folder in your local application data:

| Platform | Folder |
|---|---|
| Windows | `%LOCALAPPDATA%\EncDotNet.S100\Tides` |
| macOS | `~/Library/Application Support/EncDotNet.S100/Tides` |
| Linux | `$XDG_DATA_HOME/EncDotNet.S100/Tides`, or `~/.local/share/EncDotNet.S100/Tides` when `XDG_DATA_HOME` isn't set |

`--catalogue` keeps it somewhere else. The file format is documented in the
[station catalogue README](../src/EncDotNet.S100.Tides.Stations/README.md#bring-your-own-stations),
so you can also write your own.

`--check` asks whether there's newer data than the catalogue, and downloads
nothing. From a mirror, the default, it reads the mirror's manifest, one
request: there's newer data when the mirror's catalogue was retrieved from
NOAA later than yours. With `--from noaa`, or when the default mirror can't be
used, it asks NOAA with a few requests: a new datum epoch, stations added,
removed or moved, and datums accepted again. NOAA can have newer data for up
to a week before the mirror does. It exits with code `8` when there's newer
data. Without a network, a catalogue over 12 months old counts as stale.

| Option | Default | Description |
|---|---|---|
| `--check` | off | Only checks for newer data. Exits with `0` when the catalogue is current and `8` when it isn't. |
| `--from <source>` | the mirror, then NOAA | `mirror`, `noaa`, or the URL of a mirror's manifest. Given, there's no fallback. |
| `--catalogue <file>` | the offline cache | Where to keep the catalogue. |

```bash
s100 tides update
s100 tides update --check
s100 tides update --from noaa
s100 tides update --from noaa --check
```

## tides publish

```text
s100 tides publish <output> --catalogue <file> [options]
```

`tides publish` prepares a tide station catalogue for a mirror. It writes
the two files a mirror publishes into the `<output>` folder:
`tide-stations.json.gz`, the catalogue, and `tide-stations.manifest.json`,
its size, SHA-256, provider and dates. Upload the catalogue first, then the
manifest. The manifest format is in the
[station catalogue README](../src/EncDotNet.S100.Tides.Stations/README.md#run-a-mirror).
You only need this command to run a mirror; the EncDotNet.S100 mirror runs
it every week in the `tide-stations.yml` workflow.

`--previous` names a folder with the mirror's published files. The catalogue
is checked against them, and the command exits with code `9`, writing
nothing, when the catalogue:

- doesn't say when it was retrieved, or was retrieved before the published
  one;
- names another provider than `--provider`;
- has no tide stations;
- has lost more than `--max-drop` percent of its tide stations, of those it
  can predict on MLLW, of its current stations, or of those it can predict,
  or is missing that many of the published stations.

When the stations are the same as the published ones, field for field, the
published file is kept, so the manifest's retrieval date moves only when the
data changes. Each run sets the manifest's `checked` time to now. Pass
`--crawled` when the catalogue is a new full download, to set its `crawled`
time too. Without `--previous`, or with an empty folder, it's a first
publication.

The command writes a Markdown summary to standard output, and appends it to
`--summary` too: the result, the dates and counts, and which stations changed.

| Option | Default | Description |
|---|---|---|
| `--catalogue <file>` | required | The catalogue to publish, usually from `tides update --from noaa`. |
| `--previous <folder>` | none | The mirror's published files, to check against. |
| `--crawled` | off | The catalogue is a new full download from the provider. |
| `--provider <name>` | `NOAA CO-OPS` | The provider the catalogue must name. |
| `--max-drop <percent>` | `5` | The largest share of stations the catalogue may lose. |
| `--summary <file>` | none | A Markdown file to append the summary to, such as `$GITHUB_STEP_SUMMARY`. |

```bash
s100 tides update --from noaa --catalogue candidate/tide-stations.json.gz
s100 tides publish out/ --catalogue candidate/tide-stations.json.gz --previous published/ --crawled
```

## sources

```text
s100 sources
```

`sources` prints a table of the live data sources that `identify --source`,
`mcp serve --source` and the MCP `add_data_source` tool take: each source's
id, what it shows, the widest view it runs in, its options (`*` marks a
required one, and a key shows its environment variable) and whether it's
ready or what it still needs, such as a key's environment variable.

## list-specs

```text
s100 list-specs
```

`list-specs` prints a table of the product specifications `s100` reads, with
whether each has a bundled portrayal catalogue and whether it can be rendered
headlessly. S-57 is listed with its portrayal shown as "via S-101". The
weather formats GRIB2, NetCDF, CAP, CODSUS and TC (tropical cyclone advisories) are listed last, with their portrayal
shown as "SoundCharts, in code", and a line under the table says they aren't
S-100 products. See [Supported specifications](#supported-specifications).

## health

```text
s100 health [--host <address>] [--port <port>] [--timeout <seconds>]
```

`health` asks a running `tiles serve`, `feed serve` or `mcp serve --transport http` for its `/healthz` route
and exits with `0` when it answers `200 OK`, or `1` when nothing is listening,
the server answers with an error, or there's no answer in time. It prints what
it asked and what came back. Use it as a container health check: the
[container image](docker.md) has no shell or `curl`.

| Option | Default | Description |
|---|---|---|
| `--host <address>` | `127.0.0.1` | The server's address. |
| `--port <port>` | `8200` | The server's port. `tiles serve` listens on 8200 by default, `feed serve` on 8100 and `mcp serve --transport http` on 8300. |
| `--timeout <seconds>` | `5` | How long to wait for an answer. |

```bash
s100 health
s100 health --port 8100
```

```text
Healthy: http://127.0.0.1:8200/healthz
```

## s57 convert

```text
s100 s57 convert -o <output> <source> [options]
```

`s57 convert` translates an S-57 base cell (`.000`) and writes it as an
ISO/IEC 8211 encoded S-101 dataset (S-100 Part 10a). An inland ENC cell is
written as an S-401 dataset instead. Update files next to the base cell are
applied first. The command then prints a summary of what translated and what
didn't.

| Option | Default | Description |
|---|---|---|
| `-o`, `--output <path>` | required | The S-101 or S-401 file to write. |
| `--target <target>` | `auto` | `auto` writes S-401 for an inland ENC and S-101 otherwise. `s101` or `s401` forces that product. |
| `--national-language <code>` | from the producing agency, else `und` | The ISO 639-2 language, such as `zho`, of the cell's national names and texts, which S-57 doesn't record. See [National names and texts](s57-to-s101.md#national-names-and-texts). |
| `--report <path>` | off | Also writes the full translation diagnostics as JSON. |
| `--no-updates` | off | Converts the base cell without its update files. |
| `--strict-updates` | off | Exits with code `10` when an update file isn't applied or an update cancels the cell. The output and report are still written. |
| `--debug` | off | Prints a full stack trace on error, and [logs](#logs) at `debug`. |

```bash
s100 s57 convert -o my-s101-dataset.000 my-s57-dataset.000
s100 s57 convert -o my-s401-dataset.000 my-inland-s57-dataset.000
s100 s57 convert --target s101 -o my-s101-dataset.000 my-inland-s57-dataset.000
s100 s57 convert --strict-updates --report report.json -o my-s101-dataset.000 my-s57-dataset.000
```

An update file can be found but not applied: it's for another edition, an
update before it is missing, its records don't follow on, or an earlier one
stopped the sequence. The command prints why and still exits `0`, unless you
pass `--strict-updates`. The report's `updates` object says what happened to
each file; see
[What the report says about updates](s57-to-s101.md#what-the-report-says-about-updates).

The output is an ordinary dataset: use `info`, `validate` and `render` on it.
[Bringing S-57 into the pipeline](s57-to-s101.md) covers the summary, the
report, inland cells and the translation's known gaps.

## s101 convert

```text
s100 s101 convert --to s57 -o <output> <source> [options]
```

`s101 convert` translates an S-101 base dataset (`.000`) and writes it as an
S-57 Edition 3.1 base cell, following S-65 Annex C. Update datasets next to
the base dataset are applied first. The command then prints a summary of what
converted, what Annex C dropped or folded into `INFORM`, and what had no rule.
It warns when the dataset isn't S-101 Edition 2.0.0, the edition Annex C
converts.

The output is for testing and for tools that read only S-57, such as GDAL/OGR
and OpenCPN. It isn't a production ENC: Annex C expects the producer to finish
it by hand. The command runs the S-58 checks the library implements on the
cell and prints the results (with `--report`, as the `s58` object); see
[Check the cell against S-58](s101-to-s57.md#check-the-cell-against-s-58).
They don't change the exit code.

| Option | Default | Description |
|---|---|---|
| `-o`, `--output <path>` | required | The S-57 cell to write, or with `--exchange-set` the directory to write the exchange set into. |
| `--to <format>` | `s57` | The format to write. Only `s57` is supported. |
| `--exchange-set` | off | Writes `ENC_ROOT/CATALOG.031` and `ENC_ROOT/<cell>/<cell>.000` under the output directory. |
| `--cell-name <name>` | source file name | With `--exchange-set`, the cell's name without extension, such as `XX5CELL1`. |
| `--report <path>` | off | Also writes the full translation diagnostics, with the Annex C clause of each drop, as JSON. |
| `--no-updates` | off | Converts the base dataset without its update datasets. |
| `--strict-updates` | off | Exits with code `10` when an update dataset isn't applied. The output and report are still written. |
| `--no-optional-inform` | off | Skips the conversions to `INFORM` that Annex C marks optional. |
| `--inform-separator <text>` | `;` | The separator between strings folded into one `INFORM` or `NINFOM`. |
| `--max-inform-length <n>` | `300` | The recommended maximum length of `INFORM` and `NINFOM`. |
| `--inform-length <policy>` | `keep` | `keep` keeps a longer text and reports it; `truncate` cuts it at `--max-inform-length`. |
| `--national-language <code>` | first | The ISO 639-2 language, such as `fra`, to prefer for `NOBJNM`, `NINFOM` and `NTXTDS`. |
| `--name-without-usage <policy>` | `by-language` | A name with no `nameUsage`: `by-language` writes an English or unlabelled name to `OBJNAM` and any other to `NOBJNM`; `drop` doesn't convert it. |
| `--debug` | off | Prints a full stack trace on error, and [logs](#logs) at `debug`. |

```bash
s100 s101 convert --to s57 -o XX5CELL1.000 101XX00CELL1.000
s100 s101 convert --to s57 -o XX5CELL1.000 101XX00CELL1.000 --report report.json
s100 s101 convert --to s57 --exchange-set --cell-name XX5CELL1 -o s57set 101XX00CELL1.000
s100 s101 convert --to s57 --strict-updates --report report.json -o XX5CELL1.000 101XX00CELL1.000
```

An update dataset can be found but not applied: it can't be read, it isn't an
update, it's for another edition, an update before it is missing, or an
earlier one stopped the sequence. The command prints why and still exits `0`,
unless you pass `--strict-updates`. The report's `updates` object says what
happened to each file; see
[What the report says about updates](s101-to-s57.md#what-the-report-says-about-updates).

Read the cell back with `info`, and check an exchange set's catalogue with
`validate`. [Converting S-101 to S-57](s101-to-s57.md) covers the summary,
what Annex C drops, the options and what a producer still has to do.

## s102 convert

```text
s100 s102 convert -o <output.h5> <source> [options]
```

`s102 convert` reads bathymetry and writes it as an S-102 Edition 3.0.0
dataset with one bathymetry coverage. It reads a single-resolution BAG
(Bathymetric Attributed Grid), one band of a GeoTIFF, an ESRI ASCII grid or
an XYZ file of gridded or scattered points. It recognises the format by its
content: a BAG is an HDF5 file with a `/BAG_root` group, a GeoTIFF starts
with the TIFF or BigTIFF magic bytes, an ESRI ASCII grid starts with a header
key such as `ncols`, and an XYZ file has lines of three or four numbers, so
the extension doesn't matter. It refuses a variable-resolution BAG with exit
code `4`.

Each S-102 depth is the BAG's elevation negated, so depths are positive down.
Uncertainties are copied. A BAG null (1,000,000) becomes the S-102 fill value.
BAG grid points are cell centres with row 0 in the south, as in S-102, so the
grid origin is the south-west cell centre.

The command doesn't guess the CRS or the vertical datum:

- The horizontal CRS comes from the BAG metadata's reference system: an EPSG
  code, an EPSG `AUTHORITY` in the WKT, or a geographic CRS or standard UTM
  zone on WGS 84, NAD83 or ETRS89 described by WKT or a PROJ string.
- The vertical datum comes from the names in the metadata's vertical
  reference system, such as `VERT_CS["MLLW",VERT_DATUM["MLLW",2000]]`, when
  they name one S-100 datum that S-102 allows. `Chart Datum`, `Local Datum`
  and geodetic datums such as `NAVD88` don't.

When either can't be identified, the command stops with exit code `2` and
names the option to give. An option overrides the metadata. The summary
gives the CRS, datum and issue date it wrote and where each came from.

An ESRI ASCII grid or an XYZ file states no sign, vertical datum or date, so:

- `--positive up` or `--positive down` is required: `up` means z is an
  elevation, and each depth is z negated; `down` means z is already a depth.
  A BAG states its sign, so the command refuses `--positive` for one.
- `--vertical-datum` is required.
- The horizontal CRS comes from a `.prj` file next to the source (the same
  name with the extension `.prj`) when the command can identify it, in the
  same way as a BAG's WKT, including ESRI WKT such as
  `WGS_1984_UTM_Zone_18N`. Otherwise `--horizontal-crs` is required.
- The issue date is `--issue-date`, else today (UTC).
- The S-102 uncertainty is the fill value, unless an XYZ file has a fourth
  column, which is read as the uncertainty.

An ESRI ASCII grid's header keys (`ncols`, `nrows`, `xllcorner` or
`xllcenter`, `yllcorner` or `yllcenter`, `cellsize` or `dx` and `dy`, and
`NODATA_value`) can be in any case. Its rows run north to south, so the
command flips them, and a corner origin moves half a cell in to the
south-west cell centre. A `NODATA_value` cell becomes the fill value.

An XYZ line is `x y z` or `x y z uncertainty`, x being the easting or
longitude, separated by spaces, tabs, commas or semicolons. Lines starting
with `#` are comments, and the first line may be a header such as
`x,y,z`. A point whose z is `NaN` is skipped. Every line must have as many
numbers as the first; a ragged or non-numeric line stops the command with
exit code `5`. The command reads the points in one of two ways:

- **On a grid.** When the points lie on a regular grid, it writes that grid
  as it is, with an empty node as the fill value. The points are on a grid
  when each axis has at least two distinct values and every value is within
  5% of a spacing of a grid node, there are at least as many nodes as points
  but no more than ten times as many, and no two points share a node.
- **Binned.** Otherwise it needs `--cell-size`, in the CRS's units (metres
  for UTM, degrees for EPSG:4326), and bins the points into square cells
  with `--statistic`: `shoalest` (the least depth, so the highest point; the
  default), `mean` or `deepest`. The statistic applies to depths, after the
  sign is applied. A cell without points is the fill value; nothing is
  interpolated. With `shoalest` or `deepest` a cell's uncertainty is that of
  the point kept; with `mean` it's the largest in the cell. When
  `--cell-size` equals the spacing of points on a grid, the grid is written
  as it is.

Cell centres are whole multiples of the cell size: a point at x is in the
column whose centre is `round(x / size) * size`, rounding a half up, and the
same for y. The grid runs from the cell of the smallest x and y to the cell
of the largest, so files binned with the same cell size line up. A cell size
that would make more than 268,435,456 cells is refused. The command reads
the file twice and keeps only the grid in memory, so a file of millions of
points needs no more memory than its grid.

A GeoTIFF is read with the library's own reader, without GDAL:

- `--positive up` or `--positive down` is required: the command doesn't
  take the sign from the file. If `VerticalCSTypeGeoKey` is an EPSG depth
  CRS (axis down) or height CRS (axis up) that contradicts `--positive`, the
  command stops with exit code `2`.
- The horizontal CRS comes from `ProjectedCSTypeGeoKey` or
  `GeographicTypeGeoKey`. Otherwise, or for a user-defined CRS,
  `--horizontal-crs` is required.
- The vertical datum comes from `VerticalCSTypeGeoKey` when it is an EPSG
  tidal-datum CRS naming one S-102 datum: 5714 and 5715 (MSL), 5861 (LAT),
  5862 (LLWLT), 5863 (ISLW), 5864 (MLLWS), 5865 (MLWS), 5866 (MLLW), 5867
  (MLW), 5868 (MHW), 5869 (MHHW), 5870 (MHWS), 5871 (HHWLT) or 5872 (HAT).
  Otherwise `--vertical-datum` is required. The option overrides the file.
- The grid origin is the south-west pixel's centre. With
  `GTRasterTypeGeoKey` `PixelIsArea` (the default), the tie point is a pixel's
  outer corner, so the centre is half a pixel in; with `PixelIsPoint`, the
  tie point is the centre. For 2 m pixels, 3 rows and a tie point at (0, 0)
  → (500000, 4500000), the origin is (500001, 4499995) for `PixelIsArea` and
  (500000, 4499996) for `PixelIsPoint`. The summary prints the raster type
  and the origin.
- NaN and the `GDAL_NODATA` value become the fill value. A GDAL scale and
  offset are applied, and values in feet or US survey feet
  (`VerticalUnitsGeoKey` 9002 or 9003) are converted to metres. The issue
  date is `--issue-date`, else today (UTC). The uncertainty is the fill
  value unless `--uncertainty-band` names a band of uncertainties.

The reader takes classic TIFF and BigTIFF in either byte order, strips or
tiles, no compression, LZW, Deflate or PackBits, predictors 1 to 3, and
float16, float32, float64 or 8-, 16- or 32-bit integer samples. It reads one
strip or tile at a time, so memory is the grid plus one block. It stops with
exit code `4` for JPEG and other compressions, a ModelTransformation that
rotates or shears the grid, ground control points or a geocentric CRS, and
with exit code `5` for a corrupt TIFF or one without georeferencing. Convert
those with GDAL first, for example `gdal_translate -co COMPRESS=DEFLATE` or
`gdalwarp`.

A GeoTIFF with more than one band (samples per pixel) needs `--band`, which
numbers the bands from 1 as GDAL does: `--band 2` reads the band that
`gdal_translate -b 2` would extract. Without it the command stops with exit
code `4` and says how many bands the file has; a band the file doesn't have
stops it with exit code `2`. The bands can be interleaved in each pixel
(`PlanarConfiguration` 1) or stored one plane per band (2), with any of the
compressions and predictors above. Only the chosen band's sample type has to
be one of those listed, so an 8-bit alpha band (`ExtraSamples`) next to a
float32 depth band is fine; interleaved bands must each be a whole number of
bytes, and the same size when a predictor is used. The chosen band's GDAL
scale, offset, unit type and description are used; `GDAL_NODATA` applies to
every band. For a file with more than one band, the summary's `Source:` line
names the band, such as `band 2 of 3 (depth)`.

`--uncertainty-band` names a second band whose values are written as the
S-102 uncertainty of each cell, in metres (S-102 Edition 3.0.0 §4.4.2.1,
Table 10-3), such as the uncertainty band of a GeoTIFF exported from a BAG:

- The band has its own GDAL scale, offset and unit type, and values in feet
  or US survey feet are converted to metres as depths are.
- `--positive` doesn't apply: an uncertainty isn't negated.
- NaN and the `GDAL_NODATA` value have no uncertainty and become the fill
  value, as does every cell without a depth.
- S-102 uncertainties are positive. A negative uncertainty in a cell that
  would be written stops the command with exit code `2` before anything is
  written, naming the band, the number of cells and the first one. Check that
  the option names the uncertainty band and that its scale and offset are
  right.
- A band the file doesn't have, or the band of depths (`--band`, or band 1
  of a single-band file), stops the command with exit code `2`. On a file
  with more than one band, `--band` is still required (exit code `4`).

Both bands are read in one pass when the bands are interleaved; for a
planar file each band's strips or tiles are read in turn. The summary's
`Uncertainty:` line names the band, its description, its sample type and
any unit conversion, and counts the cells with an uncertainty.

| Option | Default | Description |
|---|---|---|
| `-o`, `--output <path>` | required | The S-102 HDF5 file to write. |
| `--vertical-datum <code>` | from the BAG | The S-100 vertical datum code (1 to 30, or 44) or a name such as `MLLW` or `Lowest Astronomical Tide`. |
| `--horizontal-crs <epsg>` | from the BAG | The EPSG code of the grid's CRS, such as `32618` or `EPSG:32618`: 4326, a WGS 84 UTM zone or WGS 84 UPS (5041, 5042). It relabels the grid and doesn't reproject or datum-shift it. |
| `--bbox <W,S,E,N>` | whole grid | Writes only the cells that overlap the box, in decimal degrees on the grid's own datum. For a UTM grid the box is projected and the rectangle around it is kept. |
| `--issue-date <YYYYMMDD>` | BAG date, else today | The issue date. Without it the command uses the BAG metadata's citation date, then its date stamp, then today (UTC). |
| `--positive <up\|down>` | required for GeoTIFF, ASCII and XYZ | Whether the values are elevations (`up`, negated to a depth) or depths (`down`). Refused for a BAG. |
| `--cell-size <size>` | grid as it is | Bins XYZ points into square cells this size, in the CRS's units. Required when the points aren't on a grid. Refused for a BAG, a GeoTIFF or an ESRI ASCII grid. |
| `--statistic <name>` | `shoalest` | The depth of a binned cell: `shoalest`, `mean` or `deepest`. Needs `--cell-size`. |
| `--band <n>` | the only band | The GeoTIFF band to read, numbered from 1 as GDAL numbers them. Required for a GeoTIFF with more than one band. Refused for a BAG, an ESRI ASCII grid or an XYZ file. |
| `--uncertainty-band <n>` | none | The GeoTIFF band of uncertainties, numbered from 1, written as the S-102 uncertainty in metres. Not the `--band`; not negated by `--positive`; a negative value is refused. Refused for a BAG, an ESRI ASCII grid or an XYZ file. |
| `--debug` | off | Prints a full stack trace on error, and [logs](#logs) at `debug`. |

```bash
s100 s102 convert -o 102US00SURVEY.h5 survey.bag
s100 s102 convert --vertical-datum 12 -o 102US00SURVEY.h5 survey.bag
s100 s102 convert --horizontal-crs 32618 --bbox -75.6,38.9,-75.5,39.0 -o 102US00SURVEY.h5 survey.bag
s100 s102 convert --positive up --vertical-datum 12 --horizontal-crs 32618 -o 102US00GRID.h5 grid.asc
s100 s102 convert --positive up --vertical-datum MLLW -o 102US00GRID.h5 survey.tif
s100 s102 convert --positive up --vertical-datum MLLW --band 1 -o 102US00GRID.h5 elevation-uncertainty.tif
s100 s102 convert --positive up --vertical-datum MLLW --band 1 --uncertainty-band 2 -o 102US00GRID.h5 elevation-uncertainty.tif
s100 s102 convert --positive down --vertical-datum MLLW --horizontal-crs 32618 --cell-size 4 -o 102US00SNDG.h5 soundings.xyz
s100 s102 convert --positive down --vertical-datum MLLW --horizontal-crs 4326 --cell-size 0.0001 --statistic mean -o 102US00SNDG.h5 soundings.xyz
```

The output's CRS must be one that S-102 Edition 3.0.0 §5.2, Table 5-1 lists:
EPSG:4326 (WGS 84), EPSG:32601 to 32660 and 32701 to 32760 (WGS 84 UTM zones
1N to 60N and 1S to 60S), or EPSG:5041 and 5042 (WGS 84 UPS North and South).
The command doesn't reproject, so it stops with exit code `2` on another CRS
before writing anything. For a BAG on NAD83 or ETRS89, the message names the
WGS 84 CRS with the same zone:

```text
Error: The BAG's horizontal CRS is EPSG:26918 (NAD83 / UTM zone 18N), which S-102 Edition 3.0.0 doesn't allow; Table 5-1 lists only [...]. s102 convert doesn't reproject. To label the grid with the matching WGS 84 CRS, pass --horizontal-crs 32618 (WGS 84 / UTM zone 18N). [...]
```

An ESRI ASCII grid or XYZ file whose `.prj` names such a CRS gets the same
message, starting `The .prj file's horizontal CRS is EPSG:26918`. For an XYZ
file the check comes before any binning.

`--horizontal-crs 32618` then writes the grid's coordinates unchanged,
labelled as WGS 84 / UTM zone 18N. For a BAG or a GeoTIFF the summary has a
`Relabelled:` line naming the source's CRS; for an ASCII grid or XYZ file the
CRS line says `(from the option; the .prj file gives 26918)`. There's no datum shift: NAD83 and ETRS89 differ from
WGS 84 by about a metre, so decide whether that's acceptable for the data
before relabelling it.

The command exits `2` for a missing CRS or datum, a CRS that S-102 doesn't
allow, a box outside the grid or an S-102 file as input, and for a missing or
refused `--positive` or `--cell-size`, scattered points without
`--cell-size`, or a cell size that gives too many cells, a
`--positive` that contradicts a GeoTIFF's vertical CRS, a `--band` or
`--uncertainty-band` the GeoTIFF doesn't have or given for another format,
an `--uncertainty-band` that is the band of depths, or a negative
uncertainty; `4` for an
unsupported format, a variable-resolution BAG, a GeoTIFF with more than one
band and no `--band`, or a GeoTIFF feature the reader doesn't support; and `5` for a BAG whose metadata or layers are
missing or don't agree, or a malformed ESRI ASCII grid, XYZ file or GeoTIFF. Check the output with `validate` and look
at it with `render`.

## nis convert

```text
s100 nis convert --to s57|s101 [--cell <name>] -o <output> <source.gdb> [options]
s100 nis convert --list <source.gdb>
```

`nis convert` reads an Esri ArcGIS Maritime S-57 Nautical Information System
(NIS) stored in a file geodatabase, and writes one of its cells as an S-57
Edition 3.1 base cell. It reads the geodatabase itself, so it needs no Esri
software. `--list` prints the cells the NIS holds (their `DSNM`) with their
feature counts. The command then prints a summary of what it read and wrote.
With `--to s101` it translates the S-57 cell on to S-101, as
[`s57 convert`](#s57-convert) does, and prints that translation's summary too.

The output is for testing, previewing and tools that read S-57. It isn't a
production ENC.

| Option | Default | Description |
|---|---|---|
| `-o`, `--output <path>` | required | The S-57 cell to write, or with `--exchange-set` the directory to write the exchange set into. |
| `--to <format>` | `s57` | `s57` writes an S-57 cell; `s101` writes an S-101 dataset, translated through S-57. |
| `--cell <name>` | the only cell | The cell to convert, as `--list` prints it (`US5CA98M.005`) or without the extension (`US5CA98M`). Needed when the NIS holds more than one. |
| `--list` | off | Lists the cells and their feature counts, and exits. |
| `--exchange-set` | off | With `--to s57`, writes `ENC_ROOT/CATALOG.031` and `ENC_ROOT/<cell>/<cell>.000` under the output directory. |
| `--cell-name <name>` | `--cell` without extension | The name of the cell to write, without extension. |
| `--bbox <W,S,E,N>` | none | Converts only features whose extent overlaps the box. |
| `--edition <n>` | `1` | The edition number written in DSID. |
| `--issue-date <YYYYMMDD>` | today (UTC) | The issue date written in DSID. |
| `--agency <code>` | commonest | The numeric S-62 producing agency written in DSID, also given to features whose agency isn't known. |
| `--agency-code <TOKEN=CODE>` | `US=550` | The numeric code of a two-character agency token in the NIS long names. Repeat for each token. |
| `--no-coverage` | off | Doesn't add M_COVR objects when the cell has none. |
| `--report <path>` | off | Also writes the translation diagnostics as JSON. |
| `--debug` | off | Prints a full stack trace on error, and [logs](#logs) at `debug`. |

```bash
s100 nis convert --list TUTORIAL_NIS.gdb
s100 nis convert --to s57 --cell US5CA98M -o US5CA98M.000 TUTORIAL_NIS.gdb
s100 nis convert --to s57 --cell US5NY1DM --exchange-set -o s57set TUTORIAL_NIS.gdb
s100 nis convert --to s101 --cell US5CA98M -o 101US00US5CA98M.000 TUTORIAL_NIS.gdb
```

To draw, tile or identify an NIS without converting it first, pass the `.gdb`
or a cell path to those commands; see
[Open an NIS directly](nis-to-s57.md#open-an-nis-directly).

Check the cell with `validate`, look at it with `render`, and convert it on to
S-101 with `s57 convert`. [Converting an NIS to S-57](nis-to-s57.md) covers
what the NIS holds, how it's converted, and the limits.

## s104 convert

```text
s100 s104 convert <input.nc> -o <output.h5> --vertical-datum <datum> [options]
```

`s104 convert` reads water level on a regular latitude/longitude grid from a
NetCDF-CF model file (NetCDF-3 or NetCDF-4), such as Copernicus Marine `zos`
or a regional ocean model's sea surface height, and writes it as an S-104
Edition 2.0.0 dataset in data coding format 2 (regular grid), one time step
per group. It prints a summary on standard error: the grid, the times, the
variable and its units, the vertical datum and where the issue time came
from.

`--vertical-datum` is required, and the command doesn't guess it. It names
the datum the written heights are relative to. Model output is usually
relative to mean sea level or a geoid, not to a chart datum. Without
`--datum-offset`, `--vertical-datum` must say what the file's heights are
measured from, and the heights are written as the file gives them, converted
to metres. A wrong datum gives a file that validates but reports wrong water
levels, and moves depths by the wrong amount wherever S-104 adjusts a chart.

`--datum-offset <metres>` moves the heights to `--vertical-datum` by a
constant offset: the height of the file's own datum above `--vertical-datum`,
negative when it lies below. Each height written is the file's height plus the
offset. For example, model heights above mean sea level, where mean sea level
lies 1.2 m above LAT, become heights above LAT with
`--vertical-datum LAT --datum-offset 1.2`. Missing heights stay the fill
value, and trends don't change. An offset that isn't a finite number of
metres, or is over 20 m either way, is refused: offsets between mean sea level
and chart datums are a few metres, so a larger one is almost certainly in the
wrong units or of the wrong sign. The offset and the sign convention are
printed in the summary and recorded in `methodWaterLevelProduct` (S-104
Edition 2.0.0 Table 12-2), as S-104 has no attribute for it.

`--datum-offset-grid <file>` moves the heights by an offset that varies over
the area, such as a separation grid of mean sea level above LAT or MLLW. The
file is NetCDF-CF with the offsets on a regular latitude/longitude grid, in
metres, centimetres, millimetres or feet; units that aren't a length, or no
units, are refused. The offset variable is the only one on the grid with
length units; when there are several, name it with
`--datum-offset-variable`. Each offset has the same sign convention as
`--datum-offset`: the height of the file's datum above `--vertical-datum`, so
each height written is the file's height plus the offset, interpolated
bilinearly between the four offset grid nodes around the water level node.
The offset grid can use longitudes from 0° to 360° or from −180° to 180°,
whichever the water level file uses. Nothing is extrapolated or skipped: if a
node written with a height lies outside the offset grid, or next to a missing
offset, or gets an offset over 20 m either way, nothing is written and the
message gives the number of such nodes and the first one. Use `--bbox` to
keep only the nodes the offset grid covers. Nodes that are fill values at
every time need no offset and stay fill values, and trends don't change. The
summary and `methodWaterLevelProduct` name the file (without its folder) and
the variable, and give the range of offsets applied. `--datum-offset` and
`--datum-offset-grid` can't be given together.

The water level variable is found by its CF `standard_name`:
`sea_surface_height_above_geoid`, `sea_surface_height_above_mean_sea_level`,
`sea_surface_height_above_geopotential_datum`,
`sea_surface_height_above_reference_datum`,
`water_surface_height_above_reference_datum` or `sea_surface_height`, in that
order. Name another with `--variable`. Heights in m, cm, mm or ft are converted
to metres; `scale_factor`, `add_offset`, `_FillValue` and `missing_value` are
applied, and missing heights become the S-104 fill value. Rows running south
and longitudes from 0 to 360 are reordered, as for
[weather grids](weather.md).

S-104 needs one even time step of whole seconds, at most 65,535 seconds
(18 h 12 min). When the file's steps are uneven, the command stops and
suggests `--step`. Trends (rising, falling, steady) are derived from the
file's neighbouring heights: a level that changes by less than
`--trend-threshold` metres in 60 minutes is steady.

The result is model output, not an official product. Its
`methodWaterLevelProduct` names the file and variable and says it isn't for
navigation.

| Option | Default | Description |
|---|---|---|
| `-o`, `--output <path>` | required | The S-104 file to write. |
| `--vertical-datum <datum>` | required | The S-100 vertical datum the written heights are relative to: a code, such as `3` (mean sea level), `12` (MLLW) or `23` (LAT), or an abbreviation (`MSL`, `MLLW`, `LAT`, …). |
| `--datum-offset <metres>` | `0` | The height of the file's datum above `--vertical-datum`, negative when it lies below; written height = file height + offset. At most 20 m either way. |
| `--datum-offset-grid <file>` | none | A NetCDF-CF grid of offsets with the same convention, interpolated bilinearly at each node. It must cover every node written with a height, with no missing offset next to one and none over 20 m either way. Not with `--datum-offset`. |
| `--datum-offset-variable <name>` | the only variable with length units | The offset variable of `--datum-offset-grid`. |
| `--data-dynamicity <code>` | `5` | The S-104 `dataDynamicity`: `1` observation, `2` astronomical prediction, `3` analysis or hybrid, `5` hydrodynamic forecast. `4` (hindcast) was dropped in Edition 2.0.0 and is refused. |
| `--variable <name>` | by standard name | The variable to read. |
| `--bbox <W,S,E,N>` | whole grid | Keeps the grid nodes in a longitude/latitude box. With `--regrid`, regrids only this box. |
| `--from <time>` | first time | The first time to keep: ISO 8601 or a date, UTC when it has no offset. |
| `--to <time>` | last time | The last time to keep. |
| `--step <step>` | every time | Keeps a time every step from the first: minutes, or with a unit (`30m`, `1h`). A multiple of the file's step. |
| `--regrid` | off | Regrids a curvilinear grid or a mesh linearly to a regular grid. Required for those files, needs `--cell-size`, and refused for a regular grid. |
| `--cell-size <degrees>` | none | With `--regrid`, the size of the regular grid's cells, in degrees. |
| `--trend-threshold <m/h>` | `0.2` | The `waterLevelTrendThreshold`, in metres per hour. |
| `--issue <time>` | from the file | The issue time. Without it: the file's `forecast_reference_time`, else its `date_issued` or `date_created` attribute, else now. |

```bash
s100 s104 convert zos.nc -o 104ZZ00ZOS.h5 --vertical-datum MSL
s100 s104 convert model.nc -o out.h5 --vertical-datum 3 --variable zeta --bbox -1.5,50.0,-1.0,50.5
s100 s104 convert model.nc -o out.h5 --vertical-datum MSL --from 2026-11-13T00:00Z --to 2026-11-14T00:00Z --step 1h
s100 s104 convert roms_his.nc -o out.h5 --vertical-datum MSL --variable zeta --regrid --cell-size 0.005
s100 s104 convert zos.nc -o 104ZZ00ZOS.h5 --vertical-datum LAT --datum-offset 1.2
s100 s104 convert zos.nc -o 104ZZ00ZOS.h5 --vertical-datum LAT --datum-offset-grid msl_above_lat.nc
```

The command exits with `2` when the file can't be converted as asked:
`--datum-offset` isn't a finite number of metres or is over 20 m either way,
both `--datum-offset` and `--datum-offset-grid` are given,
`--datum-offset-variable` is given without `--datum-offset-grid`, the offset
grid can't be read or has no offset variable in length units, a node written
with a height lies outside the offset grid or next to a missing offset or gets
an offset over 20 m either way, the file isn't NetCDF, has no water level variable or units, its times are uneven, nothing
is left after `--bbox`, `--from` and `--to`, `--regrid` is given without
`--cell-size` or for a regular grid, `--cell-size` is given without
`--regrid`, or the cell size makes more than 4096 × 4096 grid points. It
exits with `4` for grids it doesn't read: curvilinear grids and meshes
without `--regrid`,
meshes without connectivity, projected grids, grids that cross 180°, and
variables with several levels, and for a `--datum-offset-grid` that isn't a
regular latitude/longitude grid or has several times or levels.

### Regrid a curvilinear grid or a mesh

S-104 Edition 2.0.0 allows only data coding format 2, a regular grid
(Table 10-1), so a curvilinear grid (2-D latitude and longitude, as ROMS
writes) or an unstructured mesh (FVCOM, ADCIRC, UGRID) can't be written at
the model's own points as `s111 convert` does. Without `--regrid` the
command refuses them and suggests `--regrid --cell-size <DEGREES>`.
Regridding is opt-in because the heights written are then interpolated, not
the model's, so `--cell-size` alone doesn't turn it on. With `--regrid` and
`--cell-size`, the water level is interpolated linearly onto a regular grid
with cells that size:

- Grid points are the whole multiples of the cell size inside the model's
  extent, or inside `--bbox`. Each stands for the cell around it.
- Inside a curvilinear grid cell the height is bilinear between its four
  corners; inside a mesh triangle it's barycentric between its three nodes.
  The mesh's own triangles are used (FVCOM `nv`, ADCIRC `element`, UGRID
  `face_node_connectivity`); a mesh without them is refused.
- Nothing is extrapolated. Grid points outside the model, and grid points
  whose cell or triangle has a corner on land (ROMS `mask_rho`) or a missing
  height, get the S-104 fill value.
- Trends are derived from the interpolated heights, as for a regular grid.
- `methodWaterLevelProduct` says the heights were interpolated, how, and the
  cell size; S-104 has no other attribute for it.

Pick a cell size close to the model's own spacing near the area of interest:
a smaller one adds points without adding detail, and a larger one smooths
the model's features. The summary says how many grid points lie inside the
model.

Check the result with `validate`, and look at it with `info` or `render`.

## s111 convert

```text
s100 s111 convert <input.nc> -o <output.h5> [options]
```

`s111 convert` reads surface currents from a NetCDF-CF model file (NetCDF-3
or NetCDF-4), such as a regional ocean model's `uo`/`vo`, HYCOM's
`water_u`/`water_v`, an HF radar total-vector file, ROMS `u`/`v` or FVCOM
`u`/`v`, and writes them as an S-111 Edition 2.0.0 dataset, one time step per
group. It prints a summary on standard error: the grid or points, the data
coding format and why, the times, the variables and their units, the level
and where the issue time came from.

The data coding format follows the file's grid:

| The file's grid | S-111 data coding format | Positions |
|---|---|---|
| Regular latitude/longitude grid (1-D latitude and longitude) | 2, regular grid | The grid's origin and spacing. |
| Curvilinear grid (2-D latitude and longitude, as ROMS writes) | 3, ungeorectified grid | Each grid point in `Positioning/geometryValues`. |
| Unstructured mesh (latitude and longitude along one node or element dimension, as FVCOM writes, or a UGRID `mesh_topology`) | 3, ungeorectified grid | Each node or element centre in `Positioning/geometryValues`. |

S-111 Edition 2.0.0 defines format 3 for ungeorectified grids, which include
curvilinear and triangular grids, and point sets (clause 3, Table 10-1), so
the model's own points are written and nothing is interpolated. Points with no
value at any time kept, such as land, are left out.

On a curvilinear grid, velocity along the grid's axes (`standard_name`
`sea_water_x_velocity` and `sea_water_y_velocity`) is turned to east and
north by the grid's `angle` variable (in radians or degrees). ROMS `u` and
`v` on their staggered points (`lat_u`/`lon_u` and `lat_v`/`lon_v`) are
averaged to the inner rho points and turned the same way; the file must have
`angle` on the rho grid, and a `mask_rho` of 0 leaves a point out. Variables
on two different sets of points that aren't a ROMS staggered grid are
refused, never mixed. FVCOM's `u` and `v` are read at the element centres
(`lonc`, `latc`).

The current is read from eastward and northward velocities, found by CF
`standard_name` (`eastward_sea_water_velocity` and
`northward_sea_water_velocity`, or their `surface_` forms), or from a speed
and direction (`sea_water_speed` with `sea_water_velocity_to_direction` or
`direction_of_sea_water_velocity`). Name other variables with `--u-variable`
and `--v-variable`, or `--speed-variable` and `--direction-variable`. A
direction must say by its `standard_name` whether it's the direction the
current flows toward or comes from; one that comes from
(`sea_water_velocity_from_direction`) is turned round by 180°.

Speeds in m/s, cm/s, km/h or knots are converted to knots and rounded to
0.01 kn. Directions are degrees clockwise from true north toward which the
current flows, as S-111 defines them, rounded to 0.1°: from velocities,
`atan2(u, v)`, so a current flowing north is 0° and one flowing east is 90°.
A calm node has speed 0 and direction 0. A node missing either value is
written as the S-111 fill value.

The command doesn't guess the level. A file with one level is read at that
level, and its depth comes from a length-1 vertical coordinate or scalar
coordinate, or is 0 m when both variables have `surface_` standard names.
When the file doesn't give the depth, the command stops and asks for
`--depth`, in metres below the sea surface. A file with several z-levels
(a vertical coordinate with a `positive` attribute or a depth or height
`standard_name`, in units of length) is read at the shallowest level, or at
the level `--depth` names. Terrain-following levels (sigma or s-levels, such
as ROMS `s_rho` and FVCOM `siglay`) are refused, because their top layer is
below the surface. A terrain-following coordinate with a level at s = 0, which
CF defines as the sea surface, is read at that level as 0 m. The depth is
written as `depthTypeIndex` 1 with a `surfaceCurrentDepth` that is negative
below the sea surface, from vertical datum 48 (sea surface).

S-111 needs one even time step of whole seconds, at most 65,535 seconds
(18 h 12 min). When the file's steps are uneven, the command stops and
suggests `--step`. FVCOM's float `time` loses minutes, so its exact integer
`Itime` (days) and `Itime2` (milliseconds) are read instead when the file
has them, then its `Times` strings.

The result is model output, not an official product. Its
`methodCurrentsProduct` names the file, variables and level and says it isn't
for navigation.

| Option | Default | Description |
|---|---|---|
| `-o`, `--output <path>` | required | The S-111 file to write. |
| `--data-dynamicity <code>` | `5` | The S-111 `dataDynamicity`: `1` observation, `2` astronomical prediction, `3` analysis or hybrid, `4` hydrodynamic hindcast, `5` hydrodynamic forecast, `6` to `10` differences. |
| `--u-variable <name>` | by standard name | The eastward velocity, or the velocity along the grid's x axis, with `--v-variable`. |
| `--v-variable <name>` | by standard name | The northward velocity, or the velocity along the grid's y axis, with `--u-variable`. |
| `--speed-variable <name>` | by standard name | The speed, with `--direction-variable`, in place of the velocities. |
| `--direction-variable <name>` | by standard name | The direction, with `--speed-variable`. |
| `--depth <metres>` | from the file | The depth of the level to read, in metres below the sea surface. |
| `--bbox <W,S,E,N>` | whole grid | Keeps the grid nodes, or the points of a curvilinear grid or mesh, in a longitude/latitude box. |
| `--from <time>` | first time | The first time to keep: ISO 8601 or a date, UTC when it has no offset. |
| `--to <time>` | last time | The last time to keep. |
| `--step <step>` | every time | Keeps a time every step from the first: minutes, or with a unit (`30m`, `1h`). A multiple of the file's step. |
| `--issue <time>` | from the file | The issue time. Without it: the file's `forecast_reference_time`, else its `date_issued` or `date_created` attribute, else now. |

```bash
s100 s111 convert roms_his.nc -o out.h5 --depth 0
s100 s111 convert mesh_surface.nc -o out.h5 --depth 0 --bbox -71.0,41.0,-70.0,42.0
s100 s111 convert uv.nc -o 111ZZ00UV.h5
s100 s111 convert model.nc -o out.h5 --u-variable water_u --v-variable water_v --depth 0 --bbox -1.5,50.0,-1.0,50.5
s100 s111 convert radar.nc -o out.h5 --data-dynamicity 1 --from 2026-11-13T00:00Z --to 2026-11-14T00:00Z --step 1h
```

The command exits with `2` when the file can't be converted as asked: it isn't
NetCDF, has no current variables, has missing or unconvertible units, doesn't
give the depth of its only level, its times are uneven, a curvilinear grid's
velocity doesn't say whether it's east/north or along the grid, or nothing is
left after `--bbox`, `--from` and `--to`. It exits with `4` for grids and
levels it doesn't read: staggered points that aren't a ROMS grid with
`angle`, velocity along the grid with no grid angle, projected grids, grids
and point sets that cross 180°, terrain-following (sigma or s-) levels with no
level at s = 0, and variables with more than one dimension besides time,
level and the horizontal ones.

Check the result with `validate`, and look at it with `info` or `render`.

## mcp serve

```text
s100 mcp serve <dataset-or-exchange-set> [options]
s100 mcp serve --layer <dataset> [--layer <dataset> ...] [options]
```

`mcp serve` runs an [MCP server](mcp-server.md) over standard input and
output, so an AI agent that starts the process can query and render datasets
without SoundCharts. With `--transport http`, it serves the same tools over
HTTP instead, so agents on other computers, or in other containers, can
connect to it. See [MCP over HTTP](#mcp-over-http). It takes the same input forms as `render`. Datasets that
fail to load are skipped with a warning.

To use it, configure your MCP client to run the command `s100` with the
arguments `["mcp", "serve", "<dataset-or-exchange-set>"]`.

The server provides the read-only query tools and these session tools:
`open_dataset`, `close_dataset`, `close_all_datasets`, `set_palette`,
`set_display_category`, `set_display_mode`, `set_time_step`, `set_viewport`
and `render_to_image`. The session tools change only the server's in-memory
state: they never edit the source datasets or write files. `open_dataset`
adds more datasets while the server runs. Each process is one session, so
start another process for a separate session. The tide tools
`list_stations` and `predict` (kind `tide`) read the offline station catalogue
(see [`tides update`](#tides-update)). [MCP tools](mcp-server.md#mcp-tools)
lists them all.

| Option | Default | Description |
|---|---|---|
| `--layer <path>` | none | Adds a dataset. Repeat it for each dataset. Can't be combined with `--from`. |
| `--layers-from <file>` | none | Adds every dataset listed in a text file, as if each were given with `--layer`. See [Datasets from a list file](#datasets-from-a-list-file). |
| `--from`, `--exchange-set <path>` | none | Serves every dataset in an exchange set. |
| `--only <specs>` | all | Exchange-set form only. Loads only these product specifications, comma-separated. |
| `--permit`, `--hardware-id-file`, `--user-permit-file`, `--manufacturer-key-file`, `--trust-root` | none | Open data-protected datasets. See [Protected exchange sets](#protected-exchange-sets). |
| `--tide-catalogue <file>` | the offline cache | The tide and current station catalogue `list_stations` and `predict` read. See [`tides update`](#tides-update). |
| `--tide-predictions` | off | Fills S-104 and S-111 gaps with predictions from that catalogue: `sample` and `check_route` use the nearest tide station within 10 km by water where no S-104 covers a point and time, and `sample` uses the nearest current station within `--current-station-reach` where no S-111 does. See [Predicted values in sampling](mcp-server.md#predicted-values-in-sampling). |
| `--current-station-reach <metres>` | `2000` | With `--tide-predictions` only. How far, by water, a current station's prediction applies. Much shorter than a tide station's 10 km, because tidal currents change over short distances. |
| `--transport <transport>` | `stdio` | `stdio`, or `http` to serve over HTTP. |
| `--host <address>` | `127.0.0.1` | HTTP only. The address to listen on. `0.0.0.0` accepts other computers. |
| `--port <port>` | `8300` | HTTP only. The port. `0` picks a free one. |
| `--token <token>` | generated for a non-loopback host | HTTP only. The bearer token clients must send. Letters, digits, `-` and `_`. |
| `--no-token` | off | HTTP only. Serves without a token, even on a non-loopback address. |
| `--source <source>` | none | Adds a live data source at startup, as `add_data_source` does. Repeat it for each source. A source id, optionally followed by `:` and comma-separated `name=value` options, such as `nmea.weather:Input=udp:10110`; keys come from environment variables. An unknown source or option exits with code 2. It runs once `set_viewport` narrows the view to its range. See [`sources`](#sources). |
| `--fleet <file>` | none | Loads a fleet for the [fleet tools](mcp-server.md#fleet-tools). Repeat it for each file. See [Fleet files](#fleet-files). The file isn't changed. |
| `--fleet-source <source>` | none | An AIS source to follow the fleets over, as `--source` of [`fleet status`](#fleet-status). Repeat it for each source. |
| `--fleet-routes <folder>` | none | With `--fleet`: puts its vessels on the routes in a folder, as `--routes` of [`fleet check`](#fleet-check). |
| `--live-feeds` | off | With `--collections` on SoundCharts' `collections.json`, also adds the live feeds subscribed to in its Library, such as NDBC observations or AIS targets, with their saved settings; keys come from environment variables. They run once `set_viewport` narrows the view to their range. |
| `--allow-changes` | off | HTTP only. Also serves the tools that open datasets by path and change the Library. |
| `--toolsets <names>` | all | Serves only these toolsets, comma-separated: `query`, `datasets`, `presentation`, `routes`, `tides`, `library`, `watch` (chart compliance tools) and `fleet`, or a profile such as `route-planning`. See [Choose toolsets](mcp-server.md#choose-toolsets). An unknown name exits with code 2. |
| `--lua-engine <engine>` | `luacsharp` | The Lua engine that runs the portrayal rules: `luacsharp` or `moonsharp`. See [Lua engine](#lua-engine). |
| `--catalogue-version <version>` | `latest` | Which bundled catalogue edition draws S-101 charts at startup: `latest`, `match` or a bundled version such as `2.0.0`. The `set_catalogue_version` tool changes it. See [Catalogue version](#catalogue-version). |
| `--chart-theme <theme>` | `ecdis` | Visual portrayal theme for S-101 and S-57 charts at startup: `ecdis` (standard S-101/ECDIS) or `paper` (IHO S-4 / INT 1 paper-chart overlay). The `set_chart_theme` tool changes it for the session. |
| `--debug` | off | Prints a full stack trace on error, and [logs](#logs) at `debug`. |
| `--log-level <level>` | `information` | The least severe log entries written, overall or for a category. Repeatable. See [Logs](#logs). |
| `--verbose` | off | The same as `--log-level debug`. |
| `--log-format <format>` | `text` | `text`, or `json` for one JSON object per line. |

```bash
s100 mcp serve dataset.h5
s100 mcp serve --layer enc.000 --layer bathy.h5
s100 mcp serve --from exchange-set.zip --only S101,S102
s100 mcp serve --layer enc.000 --source ndbc.realtime
s100 mcp serve charts/ --toolsets route-planning
s100 mcp serve charts/ --fleet fleet.json --fleet-source ais.openwaters --fleet-routes routes/
```

Standard output carries the MCP protocol. Startup messages, load warnings and
errors go to standard error. The server runs until the client closes standard
input, or until you interrupt it.

### MCP over HTTP

```bash
s100 mcp serve charts/ --transport http
s100 mcp serve charts/ --transport http --host 0.0.0.0 --token my-token
```

With `--transport http`, `mcp serve` serves the MCP
[Streamable HTTP](https://modelcontextprotocol.io/specification/latest/basic/transports#streamable-http)
transport at `http://<host>:<port>/mcp`, and prints that URL for each network
address. It runs until you interrupt it or it's sent SIGTERM. Several clients
can connect at once, and they share one session: one client's `set_palette`
changes what `render_to_image` draws for the others.

By default only this computer can connect. With `--host 0.0.0.0`, other
computers can, and `mcp serve` generates a random token unless you pass
`--token` or `--no-token`. It prints a token it generates at startup, but not
one you pass. Clients send the token in a header:

```text
Authorization: Bearer <token>
```

A request without the token is answered `401 Unauthorized`. Pass `--token` to
keep the same token across restarts. A request whose `Origin` header names
another host is answered `403 Forbidden`, so a web page open in a browser
can't use a server on your computer.

Over HTTP, `mcp serve` leaves out the tools that reach beyond the datasets
you served, because a client could use them to read any file the server can
read or make it fetch any URL:

- `open_dataset`, `close_dataset` and `close_all_datasets`.
- The Library tools that change it: `add_library_source`,
  `refresh_library_source`, `remove_library_source`,
  `set_library_source_options`, `library_action`, `await_library_idle` and
  `set_secom_identity`.
- The fleet tools that change something or read a route file: `upsert_fleet`,
  `add_fleet_vessel` and `assign_voyage`.

The query, session, Library listing and tide tools are served. Pass
`--allow-changes` to serve every tool, as over standard input and output.
Sources you add with `--collection` are in the Library either way.

`/healthz` answers `200 OK` without a token, so `s100 health --port 8300`
checks the server. See [`health`](#health).

Over HTTP, standard output is free, so the startup messages, the endpoint
URLs, the token notice, the health-check URL and the [request log](#logs) go to
standard output. Only
warnings and errors go to standard error, so a container platform that logs
standard error as errors, such as Azure Container Apps, shows a healthy start
as information.

## feed serve

```text
s100 feed serve <path> [options]
```

`feed serve` publishes a folder, an exchange set (folder, `CATALOG.XML`,
`CATALOG.031` or `.zip`) or a single dataset as an
[S-100 feed](s100-feed-format.md) over HTTP, so SoundCharts on another
computer can browse and download it. A folder is scanned recursively.

The path is indexed in place; nothing is loaded or copied. `feed serve`
checks it again at most every `--refresh` seconds, so datasets you add or
change while it runs appear in the feed. Files that can't be read are reported
on standard error at startup and left out. The feed URLs and the
[log](#logs) go to standard output.

The server has these routes:

- `feed.json`, the feed, with an `ETag` so readers can revalidate it. It's
  compressed when the client asks.
- `items/<id>.zip`, one for each dataset, holding its updates and exchange-set
  catalogue.
- `/healthz`, which answers `200 OK` with the text `ok` while the server runs.
  It never has a token. See [`health`](#health).

By default only this computer can connect. With `--host 0.0.0.0`, other
computers can, and `feed serve` adds a random access token to every URL unless
you pass `--token` or `--no-token`. It prints one feed URL for each network
address, which includes a token it generated, but shows one you pass with
`--token` as `***`.

| Option | Default | Description |
|---|---|---|
| `--host <address>` | `127.0.0.1` | The address to listen on. `0.0.0.0` accepts other computers. |
| `--port <port>` | `8100` | The port. `0` picks a free one. |
| `--token <token>` | generated for a non-loopback host | An access token that becomes part of every URL. Letters, digits, `-` and `_`. |
| `--no-token` | off | Serves without a token, even on a non-loopback address. |
| `--title <title>` | the folder or file name | The feed's title. |
| `--refresh <seconds>` | `10` | The most often the path is checked for changes. |
| `--log-level <level>` | `information` | The least severe log entries written, overall or for a category. Repeatable. See [Logs](#logs). |
| `--verbose` | off | The same as `--log-level debug`. |
| `--log-format <format>` | `text` | `text`, or `json` for one JSON object per line. |

```bash
s100 feed serve charts/
s100 feed serve exchange-set.zip --port 9000
s100 feed serve charts/ --host 0.0.0.0
```

On the other computer, in the SoundCharts Library, choose **Add** >
**Connect to a shared feed…**, paste the URL into **Feed URL**, and choose
**Connect**.

The server runs until you press Ctrl+C or it receives SIGTERM.

## feed export

```text
s100 feed export <path> --out <directory> [options]
```

`feed export` writes the same feed as static files, so any web host can serve
it without running `s100`: a web server, S3, GitHub Pages or a NAS. It takes the
same kinds of path as `feed serve`, and writes:

- `feed.json`
- `items/<id>.zip`, one for each dataset

Upload the folder's contents, then add the URL of `feed.json` in SoundCharts.

- **Incremental.** Exporting into the same folder again rewrites only the zips
  whose datasets changed, and removes the zips of datasets that are gone. The
  stamps it compares are kept in `.s100-feed-export.json`, which you don't need
  to upload.
- **Consistent during upload.** `feed.json` is written last, so it never lists
  a zip that isn't there yet. Other files in the folder are left alone.
- **Outside the published path.** `--out` can't be inside `<path>`, or the next
  export would publish the export.

| Option | Default | Description |
|---|---|---|
| `-o`, `--out <directory>` | required | The folder to write the feed to. It's created if needed. |
| `--title <title>` | the folder or file name | The feed's title. |

```bash
s100 feed export charts/ --out site/charts
s100 feed export exchange-set.zip -o export --title "Harbour survey"
```

When some datasets can't be written, they're left out of the feed and the
command exits with code `1`.

## reference export

```text
s100 reference export --out <directory> [options]
```

`reference export` writes a product's chart reference, the one SoundCharts
shows in its Chart reference activity and Reference tab, as a static HTML
site. Open `index.html` in any browser. It needs no network: there are no
external scripts, fonts or images, so it can go on a ship's intranet, a USB
stick or a static web host.

- **Index.** Every entry, grouped by kind: feature types, symbols, line
  styles, area fills, attributes and display settings. A search box filters
  them by name, code and S-57 acronym as you type.
- **One page per entry**, with the Reference tab's sections:
  - feature types: definition, display category, Chart 1 section, and Drawn
    with, the symbols the rule draws and when, in words;
  - symbols, line styles and area fills: Day, Dusk and Night, where the
    symbol came from, Used by, Used inside and Places;
  - attributes: their listed values;
  - display settings: what they do and their default.

  Names and values in the text link to their own pages.
- **Variant tables.** When the rules have been probed for the catalogues
  (`reference probe`; the results are committed for the bundled S-101
  catalogues), feature type pages show what each combination of values
  draws, with two inputs as rows and columns and a separate block for
  simplified and paper chart symbols. Within a block, combinations of the
  other inputs that draw the same share one table, an input that changes
  nothing is named once, and selectors pick the table to show; without
  scripts, every merged table shows with the combinations it covers.
  Attribute pages show what each
  listed value draws, in simplified and paper chart symbols, and display
  setting pages show before and after pairs: off then on, or, for a depth
  such as Safety depth, the attribute just below and just above the value
  the setting was probed at (Safety contour 30 m, Safety depth 40 m, Deep
  contour 50 m). A feature type with more
  combinations than were probed is marked **Partial**.
- **Glyphs** are PNG files drawn the way SoundCharts draws its legend, in the
  chosen palette, on that palette's chart background. A line feature type,
  such as Depth Contour, shows its line. A feature type the rules draw no
  symbol, line or fill for shows **Text only** when they draw its name, such
  as Deep Water Route, and **Not drawn** otherwise, such as Data Coverage.
- **Deterministic.** Exporting the same catalogues again writes the same
  bytes, so the site can be kept in version control.

For S-101 it takes about 5 seconds and writes about 1,250 pages and 2,400
glyphs, 10 MB in all.

| Option | Default | Description |
|---|---|---|
| `-o`, `--out <directory>` | required | The folder to write the site to. It must be empty or an earlier export, which is replaced. |
| `--spec <spec>` | `S-101` | The product. Any product with a bundled portrayal catalogue works; only S-101 has probe results. |
| `--palette <palette>` | `day` | `day`, `dusk` or `night`: the palette glyphs are drawn in. Dusk and Night pages are dark. Symbol pages show all three palettes. |
| `--chart-theme <theme>` | `ecdis` | Visual portrayal theme for S-101: `ecdis` (default) or `paper` (IHO S-4 / INT 1 paper-chart overlay over the active S-101 portrayal catalogue). |
| `--catalogue <path>` | the bundled one | A portrayal catalogue folder or `.zip` holding `portrayal_catalogue.xml`, to describe instead. |
| `--feature-catalogue <file>` | the bundled one | A feature catalogue XML file to use instead. |
| `--probes <file>` | the committed results | Probe results from `reference probe -o`. They must be for the same catalogues. |
| `--no-probes` | off | Leaves out the variant tables, value columns and before and after pairs. |

```bash
s100 reference export --spec S-101 --palette day --out s101-reference
s100 reference export --spec S-101 --palette night --out s101-night
s100 reference export --spec S-124 --out s124-reference
```

## Catalogue version

The S-101 feature and portrayal catalogues are bundled at Editions 2.0.0 and
2.1.0. `render`, `tiles export`, `tiles serve`, `info`, `validate` and `mcp serve`
draw every S-101 chart with the newest unless `--catalogue-version` says
otherwise. Over MCP, the `set_catalogue_version` tool takes the same values. The
values are the ones the SoundCharts **Edition** setting offers:

| Value | Draws a chart with |
|---|---|
| `latest` (default) | The newest bundled edition. An older chart is converted forward. |
| `match` | The bundled edition of the chart's own major.minor, so a 2.0.1 chart uses 2.0.0. The newest when that edition isn't bundled or the chart declares none. |
| `2.0.0` | That edition. A newer chart is drawn as-is, not converted back: a feature type the edition doesn't have gets the question-mark symbol. |

```bash
s100 info chart.000 --catalogue-version match
s100 render chart.000 chart.png --catalogue-version 2.0.0
```

`info` shows the choice in **Drawn with**, for example `S-101 2.1.0 (converted
from 2.0.0)` or `S-101 2.0.0 (made for 2.1.0)`. `render` prints the same line
when `--catalogue-version` isn't `latest`. A version that isn't bundled is an
invalid argument: the command exits before reading the chart, and the message
lists the bundled versions, newest first. `tiles serve --cache-dir` keeps the
tiles of each catalogue version apart, so changing it never serves stale tiles.

## Protected exchange sets

Commercial S-100 data is usually encrypted under the S-100 Part 15 data
protection scheme. A data server issues a permit that opens it on one system,
which its hardware ID identifies. `render`, `tiles export`, `tiles serve`,
`identify`, `validate`, `route check`, `fleet check` and `mcp serve` open a
protected S-100 exchange set when you give them both:

```bash
s100 render exchange-set chart.png --hardware-id-file hardware-id.txt --permit permits/PERMIT.XML
```

| Option | Description |
|---|---|
| `--permit <path>` | A `PERMIT.XML` with its `PERMIT.SIGN` beside it, or the folder that holds them. Repeat it for permits from several data servers. A permit at the top of the exchange set is found without it. |
| `--hardware-id-file <path>` | A text file that holds the system's hardware ID, 32 hexadecimal digits. Repeat it for several systems. |
| `--user-permit-file <path>`, `--manufacturer-key-file <path>` | Text files that hold the system's user permit and its manufacturer key (`M_KEY`), to recover the hardware ID from. Give both or neither. |
| `--trust-root <path>` | Trusts a Scheme Administrator root certificate, a DER or PEM file, for permits. Repeat it to trust several. The IHO's root is built in. |

The `S100_HARDWARE_ID` environment variable can hold the hardware ID instead.
It's read when none of the files is given. No option takes the ID or the key as
its value, because other users can see a command's arguments. Keep the files
readable only by the account that runs `s100`.

- A permit is used only when `PERMIT.SIGN` matches it and its signer chains to
  a trusted root. A `--permit` that fails this, or a file that doesn't hold what
  it should, stops the command with exit code `1`. A rejected permit inside the
  exchange set doesn't stop it.
- A protected dataset that can't be opened is skipped with a warning that says
  why, with an [error code](error-codes.md#permits-and-protected-data): it has no
  permit, the permit is for another edition or expired before the
  dataset was issued, or the hardware ID is wrong. The rest of the exchange set
  is still used.
- Datasets are decrypted in memory and never written to disk. Images and tiles
  made from them aren't protected, and nor are the tiles in a `--cache-dir`.
- `validate` verifies a protected dataset's signature over its unencrypted
  bytes, so without a permit the dataset fails with `Error`.
- `tiles serve` checks the permit and key files with the datasets, every
  `--refresh` seconds, so a renewed permit is used without a restart.
- `mcp serve` uses the same permits for exchange sets that `open_dataset` opens
  later.

These options don't apply to S-63 protected S-57 exchange sets, which `s100`
doesn't decrypt. To read protected data in your own code, see
[Reading protected exchange sets](protected-exchange-sets.md).

## Lua engine

S-101, S-57, S-401, S-131, S-125 and S-102 are portrayed by the Lua rules in
their portrayal catalogues. `render`, `tiles export`, `tiles serve` and
`mcp serve` run those rules on Lua-CSharp unless `--lua-engine moonsharp`
selects MoonSharp, the previous engine:

```bash
s100 render chart.000 chart.png --lua-engine moonsharp
```

The engines produce the same chart, with one known exception: a sectored light
whose sectors share a nominal range can list its colours in a different order
in its light description. Lua-CSharp lists them as reference Lua does.

## Supported specifications

| Family | Specifications | Notes |
|---|---|---|
| Vector, ISO 8211 | S-101, S-401, S-57 | S-57 is translated to S-101, or to S-401 for an inland ENC, and drawn with that product's portrayal, not S-52. |
| Vector, GML | S-122, S-124, S-125, S-127, S-128, S-129, S-131, S-201, S-411, S-412, S-421 | |
| Coverage, HDF5 | S-102; S-104 data coding formats 1, 2 and 8; S-111 data coding formats 1, 2, 3 and 8 | Gridded data is drawn as a coverage; station and node data as glyphs. S-104 has no IHO portrayal, so its stations and grids use SoundCharts' own gauges and isolines; see [S-104 portrayal](../src/EncDotNet.S100.Datasets.S104/README.md#portrayal). S-111 draws current arrows over the coverage. Other data coding formats exit with code `4`. |
| Weather, not S-100 | GRIB2, NetCDF-3 and NetCDF-4 (CF), CAP 1.2 and NWS alerts GeoJSON, WPC coded surface bulletins (CODSUS), NHC tropical cyclone GIS zips (`TC`) | Wind and wave grids on a regular latitude/longitude grid, and marine weather warnings, drawn with SoundCharts' own styles; and surface analyses drawn as fronts and pressure centres. Tropical cyclone advisories are drawn in storm ink: the cone, wind radii, tracks, forecast points and storm. Not for navigation. See [Show wind and waves on the chart](weather.md). |

## addin validate

```text
s100 addin validate <folder> [--timeout <seconds>] [--format text|json]
```

`addin validate` checks an add-in the way SoundCharts does when it starts one.
The folder is an add-in folder, with an `addin.json`, or a folder of add-in
folders, such as an add-ins folder. For each add-in it:

1. Reads `addin.json` and computes the fingerprint SoundCharts shows when it
   asks you to review the add-in.
2. Starts the add-in with the host's own code and completes the handshake. An
   add-in that doesn't start, or says it's a different add-in, offers a
   capability `addin.json` doesn't declare, reports different
   [host services](addin-protocol.md#host-services) or asks for a secret
   `addin.json` doesn't declare, is an error, as it is in SoundCharts. `s100`
   has no own ship or view to share, so an add-in that calls a host service
   finds it not in this host.
3. Compares what the add-in says about itself with `addin.json`: its version,
   name, description, capabilities and options. A difference is a warning.
   SoundCharts still runs the add-in, but shows and checks what `addin.json`
   says. A warning usually means `addin.json` wasn't regenerated: build the
   add-in again.
4. Asks for its health.

The output lists the host services the add-in reads, under `Reads:`. It runs
the add-in's program, so only validate an add-in you trust. It exits
with `0` when no add-in has an error, `11` when one has, and `2` when the
folder doesn't exist or has no `addin.json`.

| Option | Default | Description |
|---|---|---|
| `--timeout <seconds>` | `30` | How long each add-in may take to start. |
| `--format <format>` | `text` | `text` or `json`. |

```bash
s100 addin validate bin/Debug/net10.0
s100 addin validate ~/addins --format json
```

```text
example.harbour-ais 0.1.0 at /home/me/HarbourAis/bin/Debug/net10.0/addin.json
  Capabilities: ais.provider.v1
  Fingerprint:  904149b42f7eaafee6d5643b13295634ccfad4860ac017a07db25d1c403514da
  Health:       serving
  Valid.
```

## addin probe

```text
s100 addin probe <folder-or-address> [--capability <capability>] [--option <name=value>]... [options]
```

`addin probe` connects to an add-in, subscribes to one capability and writes
each message that arrives to standard output as one line of JSON, in the
protocol's own field names. It writes what it connected to, and the
capability's description, to standard error.
An alerts add-in has no description to write, and `addin probe` acknowledges
none of its alerts.

The target is an add-in folder, which `addin probe` starts as `addin validate`
does, or the address of a running add-in, such as one started with
`--port 0` under a debugger. An address must be on this computer or use
`https`.

| Option | Default | Description |
|---|---|---|
| `--capability <capability>` | the add-in's only one | `ais`, `position`, `sonar`, `alerts`, `fleet`, or a full identifier such as `fleet.provider.v1`. |
| `--id <id>` | | The add-in to start, when the folder holds more than one. |
| `--option <name=value>` | | An option to send, as SoundCharts sends the add-in's settings. Repeat it for more options. |
| `--bbox <minLon,minLat,maxLon,maxLat>` | everywhere | AIS only: ask for positions in this box. A `minLon` greater than `maxLon` crosses the antimeridian. |
| `--count <n>` | `5` | Stop after this many messages. |
| `--timeout <seconds>` | `30` | Stop after this many seconds in all, starting the add-in included. |

It exits with `0` when at least one message arrived, `11` when the add-in
didn't start or answer, failed, or sent nothing before `--timeout`, and `2` for
a target it can't use or a capability the add-in doesn't offer.

```bash
s100 addin probe bin/Debug/net10.0 --bbox -122.6,47.4,-122.2,47.8 --count 10
s100 addin probe http://127.0.0.1:5000 --capability position --option Interval=00:00:01
s100 addin probe http://127.0.0.1:5000 --capability fleet --count 2
```

```text
{ "status": { "state": "AIS_STREAM_STATE_STREAMING", "message": "Streaming synthetic Puget Sound targets." } }
{ "positions": [ { "mmsi": 366900001, "timestampUnixMs": "1797812760865", "latitude": 47.6005, "longitude": -122.4, "speedOverGroundKnots": 12 } ] }
```

## addin pack

```text
s100 addin pack [project] [-c <configuration>] [-r <rid>] [--self-contained] [--zip] [-o <dir>]
```

`addin pack` runs `dotnet publish -p:AddinPack=true` for an add-in project,
which writes the add-in's folder, with its `addin.json`, ready to copy into an
add-ins folder. See [Install it in SoundCharts](create-an-addin.md#7-install-it-in-soundcharts). It needs the .NET
SDK, and refuses a project that doesn't reference `EncDotNet.S100.Addins.Sdk`
or has no `AddinId`. It prints the folder, and the zip with `--zip`.

| Option | Default | Description |
|---|---|---|
| `[project]` | the current folder | The project file, or a folder with one project file. |
| `-c`, `--configuration <configuration>` | `Release` | The build configuration. |
| `-r`, `--runtime <rid>` | | Publish for this runtime identifier, such as `win-x64`. Without it, the add-in runs on `dotnet` on any platform. |
| `--self-contained` | off | Include the .NET runtime. Needs `--runtime`. |
| `--zip` | off | Also zip the add-in folder. |
| `-o`, `--output <dir>` | the project's `bin/addin/` | Write the add-in folder, in a subfolder named for the runtime identifier or `any`, and the zip, under this folder. |

```bash
s100 addin pack HarbourAis.csproj --zip
s100 addin pack -r win-x64 --self-contained -o dist
```

```text
Add-in folder: /home/me/HarbourAis/bin/addin/any/example.harbour-ais/
Zip:           /home/me/HarbourAis/bin/addin/example.harbour-ais-0.1.0-any.zip
```

## Exit codes

| Code | Meaning |
|---|---|
| `0` | Success. |
| `1` | Unexpected error. Run again with `--debug` for a stack trace. For `feed export`, some datasets couldn't be written. For `health`, the server didn't answer `200 OK`. |
| `2` | The product specification couldn't be detected, or no datasets could be resolved or loaded from the inputs. An HDF5 file is detected only from its root `productSpecification` attribute, which S-100 requires; when that's missing, names a product the CLI doesn't read, or the file can't be read as HDF5 (for example an encrypted S-100 dataset outside its exchange set), the message says so. For `tiles export`, also: the datasets have no geometry, or the tile set is over 100,000 tiles without `--yes`. For `tiles serve`: the path isn't a raster tile set it can read, or, as for `tiles export`, the datasets can't be read or have no geometry. For `route check`: the route file can't be read. For `tides stations` and `tides predict`: there's no station catalogue, no station matches, or the station can't be predicted on the datum. For `s104 convert` and `s111 convert`: the input can't be converted as asked, including an `s104 convert --datum-offset` that isn't a finite number of metres or is over 20 m either way, both `--datum-offset` and `--datum-offset-grid`, or a `--datum-offset-grid` that can't be read, doesn't cover every node written or gives an offset over 20 m either way, `s104 convert --regrid` for a regular grid, `--regrid` without `--cell-size`, or `--cell-size` without `--regrid`. For `s102 convert`: the CRS, vertical datum, `--positive` or, for scattered XYZ points, `--cell-size` is missing, or the input can't be converted as asked. |
| `3` | The product specification doesn't support headless rendering or display-list output. |
| `4` | The dataset is recognised, but its structure or encoding isn't supported, such as an unsupported data coding format, or for `s104 convert` a grid that isn't a regular latitude/longitude grid (a curvilinear grid or mesh without `--regrid`, or a mesh without connectivity) or a `--datum-offset-grid` that isn't a regular latitude/longitude grid or has several times or levels, or for `s111 convert` a grid it can't read point by point or levels that aren't z-levels or a terrain-following level at s = 0. |
| `5` | The dataset is recognised but doesn't conform: a required attribute, dataset or group is missing or malformed. For `s102 convert`, also a malformed ESRI ASCII grid or XYZ file. |
| `6` | `validate` only: failing findings, or failed signature or checksum checks. |
| `7` | `route check` and `fleet check` only: findings at or above `--fail-on`. |
| `8` | `tides update --check` only: NOAA or the mirror has newer data than the catalogue. |
| `9` | `tides publish` only: the catalogue failed the publish check, and nothing was written. |
| `10` | `s57 convert --strict-updates` and `s101 convert --strict-updates` only: an update file wasn't applied, or (S-57) an update cancelled the cell. The output and any report are still written. |
| `11` | `addin validate` only: an add-in has an error, such as a manifest SoundCharts refuses or an add-in that doesn't start. `addin probe`: the add-in didn't start or answer, failed, or sent nothing before `--timeout`. |
| other non-zero | Invalid arguments, such as a missing file or an unknown palette. |

## See also

- [Render S-102 to PNG](scenarios/render-s102-to-png.md): a worked example of
  the `render` command.
- [Compose S-101 and S-102](scenarios/compose-s101-s102.md): a composite
  render of a chart and a bathymetry surface.
- [Find when the tide is above a height](scenarios/tide-above-a-height.md):
  `tides predict` and the `predict` (kind `tide`) MCP tool at Seattle.
- [Serve charts to a web map or GIS](scenarios/serve-chart-tiles.md): a worked
  example of `tiles serve` with QGIS, MapLibre and Leaflet.
- [Run s100 in Docker](docker.md): the container image, with Docker Compose
  examples for `tiles serve` and `mcp serve`.
- [S-98 interoperability](design/s98-interoperability.md): how composite
  layers are ordered.
- [PMTiles](https://docs.protomaps.com/pmtiles/): the single-file tile
  archive format `tiles export` writes, and how to serve and view it.
