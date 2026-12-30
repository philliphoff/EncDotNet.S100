# EncDotNet.S100

[![CI](https://github.com/philliphoff/EncDotNet.S100/actions/workflows/ci.yml/badge.svg)](https://github.com/philliphoff/EncDotNet.S100/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/github/license/philliphoff/EncDotNet.S100)](https://github.com/philliphoff/EncDotNet.S100/blob/main/LICENSE)
[![Release](https://img.shields.io/github/v/tag/philliphoff/EncDotNet.S100?label=release&sort=semver)](https://github.com/philliphoff/EncDotNet.S100/releases)
[![.NET](https://img.shields.io/badge/.NET-10-512bd4)](https://dotnet.microsoft.com/)
[![NuGet](https://img.shields.io/nuget/v/EncDotNet.S100.Core)](https://www.nuget.org/packages?q=EncDotNet.S100)
[![Docs](https://img.shields.io/badge/docs-soundcharts.app-blue)](https://soundcharts.app/docs/)
[![Discord](https://img.shields.io/discord/1516327073663156294?label=Discord&logo=discord&logoColor=white)](https://discord.gg/kf6B9EZqqB)

## Overview

**EncDotNet.S100** is a managed, cross-platform implementation of the
IHO [S-100](https://iho.int/en/s-100-edition-5-2-0) Universal
Hydrographic Data Model for .NET. In plain terms, it reads and draws
**electronic nautical charts and related marine data layers** —
depths, currents, water levels, navigational warnings, aids to
navigation, and more — and draws weather forecasts, warnings and
observations over them. It runs on macOS, Windows, and Linux. It
provides:

- A set of **reusable libraries** for reading, portraying, rendering,
  and **validating** S-100 product data — from ISO 8211 ENC cells to
  HDF5 coverage grids to GML feature collections — behind a common
  pipeline abstraction, plus managed readers for weather data that isn't
  S-100 (GRIB2, NetCDF-CF, CAP warnings, NHC tropical cyclone advisories
  and WPC surface analyses).
- A **cross-platform desktop viewer** (Avalonia + Mapsui) that loads
  any combination of supported products from an exchange set or as
  loose files and renders them, time-aligned, on an interactive map.
- A **standalone command-line tool** (`s100`) that renders any
  supported dataset to an image or a web-map tile set, validates and
  converts datasets, checks routes, predicts tides, and **serves charts**
  as XYZ tiles, WMTS and WMS to web maps and GIS desktops. It's
  self-contained, with no .NET install required, and also ships as the
  `ghcr.io/philliphoff/s100` container image.
- An **MCP server** that exposes datasets to AI agents — feature
  discovery and query (`identify_features`, `nearest_features`,
  `query_features`, `describe_feature`), coverage sampling, route
  checks and tide predictions. It runs inside the viewer, where it also
  plans routes and drives the view, or headless with `s100 mcp serve`
  over standard input and output or HTTP.

The goal is to make S-100 data approachable for .NET developers and
end users without requiring native dependencies, commercial S-52
assets, or platform-specific tooling. Everything runs on macOS,
Windows, and Linux.

## Getting started

**Just want to look at charts?** Download the desktop viewer from the
[latest release](https://github.com/philliphoff/EncDotNet.S100/releases)
— a pre-built, self-contained app for macOS, Windows, and Linux (no
.NET install required) — and open a file or exchange set. The
[getting-started guide](docs/getting-started.md#desktop-app) walks
through it, and the [viewer section](#the-viewer) below tours the
features.

**Building on top of the data?** **[docs/getting-started.md](docs/getting-started.md)**
walks you from zero to a rendered PNG with either the `EncDotNet.S100`
library facade or the standalone `s100` command-line tool.

**Want wind, waves and weather on the chart?** Open a GRIB2 or NetCDF
forecast, a CAP warning feed, an NHC advisory or a WPC surface analysis
like any other dataset, or fetch them from the viewer's Library; see
[Show wind and waves on the chart](docs/weather.md).

**Serving charts to a web map or GIS?** Point `s100 tiles serve` at a folder
of charts, or run it in Docker; see
[Serve charts to a web map or GIS](docs/scenarios/serve-chart-tiles.md) and
[Run s100 in Docker](docs/docker.md).

```csharp
using EncDotNet.S100;

using var dataset = S100Dataset.Open("chart.000");   // detects the spec
using var renderer = new PngS100DatasetRenderer();
byte[] png = await renderer.RenderAsync(dataset);     // bundled FC + PC
File.WriteAllBytes("out.png", png);
```

The runnable
[`samples/EncDotNet.S100.Samples.Quickstart`](samples/EncDotNet.S100.Samples.Quickstart/README.md)
console project demonstrates this end-to-end against a bundled synthetic
fixture — `dotnet run` it with no setup. The
[`samples/EncDotNet.S100.Samples.RouteCheck`](samples/EncDotNet.S100.Samples.RouteCheck/README.md)
checks a passage against synthetic charts, depths, water levels, areas and
warnings with `RouteChecker`.

For non-visual C# services and QA pipelines, start with
[Validating datasets in C#](docs/validation.md),
[Headless feature inspection and spatial queries](docs/headless-api.md),
[Route planning and navigability](docs/route-planning.md) and
[AIS vessel tracking](docs/ais-tracking.md).

## Choosing an entry point

| Entry point | Packages | Best for | Catalogue caching & lifetime |
|---|---|---|---|
| **`S100Dataset` facade** (`S100Dataset.Open`, `S100FeatureCatalogue.Bundled`, `S100ExchangeSet.OpenAsync`) | `EncDotNet.S100` | Single-dataset scripts, quick inspection, zero-wiring PNG rendering, S-100 `CATALOG.XML` exchange sets. | Each `S100Dataset` lazily creates its own private pipeline host (`FeatureCatalogueManager` + `PortrayalCatalogueManager`) on first use and disposes it in `Dispose()`. Dispose datasets before disposing a borrowed `IAssetSource` or `S100ExchangeSet`. |
| **`BundledDatasetProcessorFactory` / `IDatasetProcessor`** (or custom `DatasetPipelineFactory`) | `EncDotNet.S100` + `EncDotNet.S100.Datasets.Pipelines` | Multi-chart batch processing, loose files with sequential updates (`CreateProcessorWithFilesystemUpdates`), S-98 compositing, spatial picking (`HitTestFeatures`, `IdentifyFeaturesService`, `SampleCoverageService`), and shared catalogue caching. | One `BundledDatasetProcessorFactory` owns one shared `FeatureCatalogueManager` (`ConcurrentDictionary<SpecRef, Lazy<...>>`) and `PortrayalCatalogueManager` — concurrent charts parse each `(spec, edition)` feature catalogue XML at most once. Dispose every processor via `(processor as IDisposable)?.Dispose()` (or `DatasetProcessorOwner`) **before** disposing the factory. |
| **Product-native readers** (`S101Dataset`, `S102DatasetReader`, `S104DatasetReader`, `S124Dataset` + `S124NavigationalWarning`, `S57Dataset`) | Individual `EncDotNet.S100.Datasets.*` + `EncDotNet.S100.Core` (+ `Hdf5.PureHdf`, `Features`, `Specifications` as needed) | Zero-Skia headless services, strongly typed `DataModel` projections (GML products), custom validation rule packs, dataset writers, and S-57 translation / diagnostics. | Caller owns any `FeatureCatalogueManager` or `PureHdfFile` explicitly; no SkiaSharp or native graphics dependencies. |

See [Disposal ordering and shared catalogue caching](docs/loading-datasets.md#disposal-ordering-and-shared-catalogue-caching)
and [Headless feature inspection and spatial queries](docs/headless-api.md) for
concurrency limits and zero-Skia vs. Linux ARM64 packaging details.

## Supported standards

Every supported S-100 product ships a managed reader and a portrayal pipeline,
and every product with a ✅ below ships a normative validation rule pack.

| Standard | Subject | Reader / Encoding | Feature catalogue & portrayal | Validation pack | S-57 translation / derivation |
|---|---|---|---|---|---|
| **S-101** | Electronic Navigational Charts | ISO 8211 | Bundled FC & PC (Ed 2.0.0, 2.1.0); Lua (Part 9A) | ✅ (S-158:100 & S-158:101) | S-57 → S-101 & S-101 → S-57 (S-65 Annex B/C) |
| **S-102** | Bathymetric Surfaces | HDF5 | Bundled FC & PC; Coverage (Lua) | ✅ | — |
| **S-104** | Water Level Information | HDF5 | Bundled FC; SoundCharts portrayal (Ed 2.0.0 defines no PC) | ✅ (gridded & stations) | — |
| **S-111** | Surface Currents | HDF5 | Bundled FC & PC; Arrow symbology | ✅ (gridded & stations) | — |
| **S-122** | Marine Protected Areas | GML | Bundled FC & PC; Lua | ✅ | — |
| **S-123** | Marine Radio Services | GML | Bundled FC & PC; Lua (Part 9A) | ✅ | — |
| **S-124** | Navigational Warnings | GML | Bundled FC & PC; XSLT | ✅ | — |
| **S-125** | Marine Aids to Navigation | GML | Bundled FC & PC (XSLT status flags) + S-101 Lua AtoN projection | ✅ | AtoN portrayal projection onto S-101 Lua rules |
| **S-127** | Marine Resources & Services | GML | Bundled FC & PC; Lua | ✅ | — |
| **S-128** | Catalogue of Nautical Products | GML | Bundled FC & PC; XSLT | ✅ | — |
| **S-129** | Under Keel Clearance Management | GML | Bundled FC & PC; XSLT | ✅ | — |
| **S-131** | Marine Harbour Infrastructure | GML | Bundled FC & PC; Lua (Part 9A; no headless PNG) | ✅ | — |
| **S-201** | Aids to Navigation Information (IALA) | GML | Bundled FC & PC; XSLT | ✅ | — |
| **S-401** *(IEHG)* | Inland ENC | ISO 8211 (`S101Dataset`) | Bundled IEHG FC & draft PC (Ed 1.3.0); Lua (Part 9A) | — (`null`) | Target of S-57 IENC (`PRSP` = 10) translation |
| **S-411** | Sea Ice Information | GML | Bundled FC & PC; XSLT | ✅ | — |
| **S-412** *(draft)* | Marine Weather Warnings | GML | Bundled FC & PC; XSLT | ✅ | — |
| **S-421** | Route Plans | GML | Bundled FC & PC; XSLT | ✅ | — |
| **S-57** *(legacy)* | Electronic Navigational Charts (Ed 3.1) | S-57 ISO 8211 | Portrayed via S-101 (maritime) or S-401 (IENC) Lua pipeline (not S-52) | ✅ (native S-58 Ed 8.0.0) | Translates to S-101 or S-401 (`S57ToS101Translator`) |
| **AML** *(NATO, non-S-100)* | Additional Military Layers | S-57 ISO 8211 (`PRSP` 51–57) | SoundCharts overlay portrayal (RAL, CLB, MFF, ESB, NCD/LND; no headless PNG; not for navigation) | — (`null`) | Read directly via `EncDotNet.S57`; never translated to S-101 |

S-401 (IEHG inland ENC) shares the S-100 Part 10a ISO 8211 encoding and
the Part 9A Lua portrayal model with S-101, so it is read and portrayed
through the S-101 pipeline with the bundled IEHG Feature and Portrayal
Catalogues (see `src/EncDotNet.S100.Specifications/content/S401/README.md`
for their provenance). S-401 cells are told apart from S-101 and S-57
cells by the product identifier each declares in its ISO 8211 `DSID`
record. Edition 1.3.0 of the S-401 Portrayal Catalogue is still a draft
and `Validate()` returns `null` until IEHG S-158:401 leaves draft.

S-57 cells are translated to the in-memory S-101 model and rendered
through the S-101 portrayal pipeline — or, for an inland ENC (a cell
declaring `DSID`/`PRSP` = 10), through the same pipeline with the S-401
catalogues. Validation runs the native IHO S-58 Ed 8.0.0 checks
(`S58Rules`) directly on the S-57 cell itself rather than on the
translated output; see [Bringing S-57 into the pipeline](docs/s57-to-s101.md).
This is a best-effort path for viewing legacy chart collections; it is
**not** an S-52 implementation.

NATO AML cells (`DSID`/`PRSP` 51–57) are read directly with
`EncDotNet.S57` and drawn with SoundCharts' own overlay portrayal on
the *Additional military layers* plane (`S98DisplayPlane.AdditionalMilitaryLayers`).
They are never translated to S-101, never used for depths or route
checks, and aren't for navigation.

### Weather data (not S-100)

The same pipeline also reads weather data, opened, time-aligned and picked
like an S-100 product. None of it is S-100 data, and none of it is for
navigation: the viewer, `s100` and the MCP server label it so wherever it
appears. Its portrayal is SoundCharts' own, since none of these formats
defines one.

| Data | Formats | What's drawn |
|---|---|---|
| Forecast and analysis grids | GRIB2; NetCDF-3 and NetCDF-4 with CF conventions | Wave height, wind barbs and speed, isobars, sea surface temperature and isotherms, surface currents, restricted visibility, freezing spray, air temperature, precipitation rate and amount, thunderstorm risk (CAPE) and cloud cover |
| Marine weather warnings | CAP 1.2 (one alert or an Atom feed), NWS alerts GeoJSON | Warning areas hatched by severity while they're in force |
| Tropical cyclones | NHC advisory GIS shapefile zips | Cone, forecast and past track, wind radii, and the storm at the view time |
| Surface analyses | WPC coded surface bulletins (`CODSUS`, and coded forecasts such as `CODSRP`) | Fronts, troughs, highs and lows |
| Buoy and coastal station observations | NOAA NDBC, fetched live | Wind barb and wave height at each station |
| Own-ship wind | NMEA 0183 | True wind barb beside own ship |

Route checks compare forecast wind and wave height with the vessel's limits
along the route and test it against NHC wind radii and cones; see
[Route checks](docs/route-checks.md#weather-along-the-route).
[Show wind and waves on the chart](docs/weather.md) lists the parameters,
where to get the data and what isn't supported.

## The Viewer

![SoundCharts showing NOAA charts and S-102 bathymetry over Elliott Bay, Seattle](site/src/assets/shots/H1.png)

**SoundCharts: S-100 Viewer** (project `EncDotNet.S100.Viewer`; website [soundcharts.app](https://soundcharts.app)) is a
cross-platform desktop nautical chart viewer built on [Avalonia](https://avaloniaui.net/) and
[Mapsui](https://mapsui.com/). It loads any combination of the
supported products and renders them time-aligned over a bundled
offline basemap (Natural Earth land; OpenStreetMap optional). Headline features:

- **Multi-product paint stack** driven by the S-98 interoperability
  authority (display planes, within-plane priority, inter-product
  rules) rather than load order.
- **Activity-bar panels** for the Library, Datasets, Layer Stack, ECDIS
  Display Controls, Object Information (pick reports) and Legend,
  Routes, Vessels (AIS targets + own-ship), Validation, Logs and
  Settings — every panel can be docked, hidden, or rearranged, and the
  layout persists between sessions.
- **Library** of chart collections — local folders, exchange sets,
  online catalogues (NOAA, USACE inland ENC, community lists, S-100
  feeds) and SECOM services — browsed, filtered and downloaded without
  loading every dataset.
- **Interactive route planning** — build editable, persistent routes
  aligned to the in-repo S-421 route model: a numbered waypoint / leg
  timeline with per-leg great-circle or rhumb-line geometry and live
  distance and bearing, drawn and edited directly on the map (and
  drivable by an AI agent through the MCP route tools). Routes import
  and export as RTZ and S-421.
- **Route checks** against everything loaded — charted dangers, S-102
  depths, S-104 or predicted tide for under-keel clearance at each
  leg's ETA, regulated areas, navigational warnings, forecast wind and
  waves, and tropical cyclone wind radii — with
  a findings list and a clearance profile.
- **Tide and current predictions** at NOAA stations, offline, on the
  map and the Timeline, and to adjust charted depths where no S-104
  covers the area.
- **Weather overlays** (not for navigation): wind, waves, pressure, sea
  temperature, currents, visibility, freezing spray, rain, thunderstorm
  risk and cloud cover from GRIB2 and NetCDF; CAP and S-412 warnings; NHC
  tropical cyclone advisories; WPC surface analyses; NDBC buoys and
  own-ship NMEA instruments. The Library fetches GFS and GFS-Wave
  forecasts, WAVEWATCH III, sea surface temperature and surface currents
  (ERDDAP, HYCOM), NWS marine alerts, NHC's active storms and WPC's latest
  analysis for the map view. See
  [Show wind and waves on the chart](docs/weather.md).
- **Measure and range & bearing tools**, S-102 relief shading, and
  predefined display combinations.
- **Pick / Object Information** for both vector and coverage
  products, with FC-decoded attribute names, follow-the-`xlink`
  reference navigation, and an embedded time-series chart for
  fixed-station S-104 / S-111 observations.
- **ECDIS-style controls** — display category, display planes, text
  groups, per-spec viewing groups, Day / Dusk / Night palettes, and
  mariner settings (safety contour, depth contours, four shades,
  simplified symbols, radar overlay).
- **Global timeline** for time-varying datasets (S-104, S-111,
  S-411, weather) and tide predictions.
- **Validation panel** with click-to-zoom, severity colouring, and
  an overlay marker layer.
- **In-app feedback and crash recovery** — a Report Feedback flow
  that bundles diagnostics into a pre-filled GitHub issue, plus
  next-startup detection and reporting of unclean shutdowns.
- **Live overlays** through the dynamic-feature-source abstraction —
  an own-ship glyph with true-scale hull + arrowhead + CCRP cross at
  zoom, plus an **AIS-target overlay** that combines your own receiver,
  [Open Waters](https://openwaters.io/ais/), [aisstream.io](https://aisstream.io),
  remote endpoints and add-ins,
  rendered with a per-class palette using the same hull/arrowhead vocabulary.
- **UI in several languages**, including Chinese, French, German, Japanese
  and Spanish; see
  [the full list](src/EncDotNet.S100.Viewer/README.md#ui-language). The
  translations are made by machine; to correct one, see
  [Translations](docs/translations.md).
- **Optional MCP server** (off by default) exposing the loaded
  datasets to AI agents.
- **NATO Additional Military Layers** (AML) cells, drawn with
  SoundCharts' own portrayal on their own display plane.

See [the viewer README](src/EncDotNet.S100.Viewer/README.md) for the
full feature guide, and the per-product gallery below for what each
product looks like in the viewer.

### Gallery

The gallery images are the [soundcharts.app](https://soundcharts.app) captures,
made by [`site/capture/capture.cs`](https://github.com/philliphoff/EncDotNet.S100/blob/main/site/capture/capture.cs) from public NOAA and
USACE data and the repo's test fixtures; [`manifest.json`](https://github.com/philliphoff/EncDotNet.S100/blob/main/site/src/assets/shots/manifest.json)
records the datasets and viewer calls behind each one.

| Product | Screenshot |
|---|---|
| S-101 ENC | ![S-101 ENC, Quebec City harbour](site/src/assets/shots/P01.png)<br>Quebec City harbour, from the Canadian Hydrographic Service's S-100 sample data.<sup>1</sup> |
| S-57 (via S-101) | ![NOAA S-57 ENC of Elliott Bay rendered through the S-101 pipeline](site/src/assets/shots/P02.png)<br>NOAA ENC, Elliott Bay, Seattle. |
| S-57 Inland ENC | ![USACE inland ENC at St. Louis](site/src/assets/shots/P11.png)<br>USACE inland ENC, Mississippi and Missouri at St. Louis. |
| S-102 Bathymetry | ![S-102 Bathymetry](site/src/assets/shots/P03.png)<br>NOAA S-102 over the NOAA ENC, four-shade depth zones. |
| S-104 Water Level | ![S-104 Water Level](site/src/assets/shots/P04.png)<br>NOAA S-104 water-level pilot, Charleston (repo fixture). |
| S-111 Surface Currents | ![S-111 Surface Currents](site/src/assets/shots/P05.png)<br>NOAA CBOFS S-111 forecast, Chesapeake Bay entrance. |
| S-122 Marine Protected Areas | ![S-122 MPAs](readme/S122Screenshot.png) |
| S-124 Navigational Warnings | ![S-124 Navigational Warnings](site/src/assets/shots/P06.png)<br>Synthetic warnings (repo fixture). |
| S-125 Marine AtoN | ![S-125 Marine Aids to Navigation](site/src/assets/shots/P07.png)<br>S-125 derived from NOAA ENC aids to navigation, Elliott Bay. |
| S-127 Marine Services | ![S-127 Marine Resources & Services](readme/S127Screenshot.png) |
| S-128 Catalogue | ![S-128 Catalogue of Nautical Products](readme/S128Screenshot.png) |
| S-129 UKC | ![S-129 Under Keel Clearance](site/src/assets/shots/P10.png)<br>UKC plan, Torres Strait (repo fixture). |
| S-131 Marine Harbour | ![S-131 Marine Harbour Infrastructure](site/src/assets/shots/P12.png)<br>S-131 derived from NOAA ENC harbour features, Elliott Bay. |
| S-411 Sea Ice | ![S-411 Sea Ice](site/src/assets/shots/P08.png)<br>US National Weather Service ice analysis, Alaska. |
| S-421 Route Plan | ![S-421 Route Plan](site/src/assets/shots/P09.png)<br>Route plan, Baltic (repo fixture). |

Weather overlays (not for navigation):

| Data | Screenshot |
|---|---|
| Wind and waves | ![Hurricane Erin off Cape Hatteras: NOAA GFS-Wave wave height and GFS wind barbs and isobars over the NOAA charts](site/src/assets/shots/W1.png)<br>NOAA GFS-Wave and GFS, Hurricane Erin off Cape Hatteras. |
| Sea temperature and currents | ![The Gulf Stream in the Florida Straits: MUR sea surface temperature with isotherms and AOML current arrows](site/src/assets/shots/W2.png)<br>NASA JPL MUR SST and NOAA AOML altimetry currents, Florida Straits. |
| Freezing spray | ![Freezing spray round Kodiak Island with air temperature isotherms and isobars from NOAA GFS](site/src/assets/shots/W3.png)<br>NOAA GFS, Kodiak Island and Shelikof Strait. |
| Tropical cyclones | ![Hurricane Erin north of Puerto Rico: the NHC cone, forecast track and wind radii](site/src/assets/shots/W4.png)<br>NHC advisory, Hurricane Erin north of Puerto Rico. |
| Surface analysis | ![WPC surface analysis off the Carolinas: a low and its cold front with GFS isobars](site/src/assets/shots/W5.png)<br>WPC coded surface analysis with GFS isobars, off the Carolinas. |
| Restricted visibility | ![Sea fog off eastern Maine from NOAA GFS visibility](site/src/assets/shots/W8.png)<br>NOAA GFS, Penobscot Bay. |
| Rain and thunderstorms | ![Rain and thunderstorm risk over south Florida from NOAA GFS](site/src/assets/shots/W9.png)<br>NOAA GFS, south Florida. |

<sup>1</sup> The S-101 chart of Quebec City was made by the EncDotNet.S100 project and contains intellectual property of the Canadian Hydrographic Service (CHS) of the Department of Fisheries and Oceans. This product does not meet the requirements of the Navigation Safety Regulations, 2020 under the Canada Shipping Act, 2001. Charts and publications issued by or on the authority of CHS must be used to meet the requirements of those regulations. The copyright in the data are and remain the property of His Majesty the King in Right of Canada and shall not be sold, licensed, leased, assigned or given to a third party. The incorporation of CHS data in this product does not constitute an endorsement or an approval of this product by the Canadian Hydrographic Service, the Department of Fisheries and Oceans or His Majesty the King in Right of Canada.

## Command-line tool

`s100` is a cross-platform console tool that drives the same portrayal
and validation pipelines as the viewer through a headless Skia
renderer, with no UI. It renders any supported product to an image or a
tile set, **validates** datasets and exchange sets against the normative
rule packs, checks routes, converts between S-57 and S-101, predicts
tides, and **serves** datasets to web maps, GIS desktops and AI agents.
It reads the same weather files as the viewer.

```sh
s100 render dataset.h5 out.png --palette night -w 2048 -h 1536
s100 validate exchange-set/          # normative rules + exchange-set integrity
s100 info dataset.h5                 # detected spec, edition, and time steps
s100 route check route.rtz charts/ --draft 9.5
s100 fleet check --fleet fleet.json --routes routes/ --charts charts/
s100 tides predict 9447130           # NOAA station, offline after `tides update`
s100 render --layer chart.000 --layer gfswave.grib2 waves.png --time-step 2
s100 tiles export charts/ -o charts.pmtiles
s100 tiles serve charts/             # XYZ tiles, TileJSON, WMTS and WMS
s100 mcp serve charts/ --transport http
```

`tiles serve` renders a folder of S-57 cells, S-100 exchange sets and
loose datasets on demand, or serves a built PMTiles, MBTiles,
GeoPackage or `{z}/{x}/{y}` tile set, and picks up new editions copied
into the folder while it runs. MapLibre, Leaflet, QGIS, ArcGIS Pro and
GDAL can all use it; see
[Serve charts to a web map or GIS](docs/scenarios/serve-chart-tiles.md).

Each [release](https://github.com/philliphoff/EncDotNet.S100/releases)
attaches a self-contained, per-platform archive that bundles the .NET
runtime and native libraries, so **no .NET installation is required** —
download, extract, and run. The same executable also ships inside the
viewer application bundle, and as the `ghcr.io/philliphoff/s100` container
image for Linux x64 and arm64:

```sh
docker run --rm -p 8200:8200 -v "$PWD/charts:/data:ro" \
  ghcr.io/philliphoff/s100 tiles serve /data --host 0.0.0.0 --no-token
```

[Run s100 in Docker](docs/docker.md) covers Docker Compose, health
checks, memory limits, prebuilt tiles for small computers, and the MCP
server in a container. See [docs/cli.md](docs/cli.md) for the full
command and option reference, and
[Use the command line](docs/weather.md#use-the-command-line) for weather
files.

## Libraries

For developers consuming EncDotNet.S100 directly, the solution is
split into focused packages.

### Convenience facade

| Package | Description |
|---|---|
| **EncDotNet.S100** | Open a dataset, read its features, and render it to an image using the bundled feature and portrayal catalogues, without wiring catalogues or pipelines by hand. Start here; use the focused packages below when you need finer control. |

### Core framework

| Package | Description |
|---|---|
| **EncDotNet.S100.Core** | Pipeline abstractions (asset sources, HDF5, Lua, coverage + vector pipelines), the validation framework, and the dynamic-feature-source abstraction. |
| **EncDotNet.S100.Features** | Parser for S-100 Feature Catalogue XML files (ISO 19110 / S-100 Part 5). |
| **EncDotNet.S100.ExchangeSets** | Reader for S-100 Exchange Set catalogues and dataset/support file discovery, with signature/checksum **integrity verification** and S-100 Part 15 data-protection (decryption) support. |
| **EncDotNet.S100.Portrayals** | Parser for S-100 Portrayal Catalogues (symbols, line styles, area fills, colour profiles, viewing groups). |
| **EncDotNet.S100.Specifications** | Bundles official feature and portrayal catalogues as embedded resources. |
| **EncDotNet.S100.Collections** | Indexes collections of S-100 and S-57 datasets without loading them — local folders, exchange sets, online chart catalogues and SECOM services — and downloads and syncs online items. The viewer's Library and the `s100` MCP Library tools are built on it. |

### Encoding and scripting backends

| Package | Description |
|---|---|
| **EncDotNet.S100.Hdf5.PureHdf** | HDF5 reader implementation using [PureHDF](https://github.com/Apollo3zehn/PureHDF) (fully managed, no native dependencies). |
| **EncDotNet.S100.Scripting.LuaCSharp** | Lua 5.2 scripting engine using [Lua-CSharp](https://github.com/nuskey8/Lua-CSharp). The default engine for Lua portrayal. |
| **EncDotNet.S100.Scripting.MoonSharp** | Lua 5.2 scripting engine using [MoonSharp](https://github.com/moonsharp-devs/moonsharp). Selectable instead of Lua-CSharp. |
| **EncDotNet.S100.Crs.ProjNet** | CRS transform backend (`ICrsTransformFactory`) using [ProjNet](https://github.com/NetTopologySuite/ProjNet4GeoAPI) — WGS84 UTM zones and EPSG:4326 ↔ EPSG:3857. Mapsui-free, so headless consumers (the facade and the `s100` CLI) can reproject coverage products without linking a map renderer. |

### Product datasets

| Package | Description |
|---|---|
| **EncDotNet.S100.Datasets.S101** | S-101 ENC reader & writer (incl. sequential updates and S-401 inland ENCs), Lua portrayal pipeline, IHO S-158:100 & S-158:101 validation pack (`S101DatasetRules`). |
| **EncDotNet.S100.Datasets.S102** | S-102 bathymetry reader, coverage pipeline, validation pack. |
| **EncDotNet.S100.Datasets.S104** | S-104 water level reader, station-series writer (including tide predictions), coverage pipeline, validation pack. |
| **EncDotNet.S100.Datasets.S111** | S-111 surface currents reader, coverage pipeline (per-feature arrow symbology), validation pack. |
| **EncDotNet.S100.Datasets.S122** | S-122 marine protected areas reader, Lua portrayal pipeline, validation pack. |
| **EncDotNet.S100.Datasets.S123** | S-123 marine radio services reader, typed model with radio information, validation pack. |
| **EncDotNet.S100.Datasets.S124** | S-124 navigational warnings reader, XSLT portrayal pipeline, validation pack. |
| **EncDotNet.S100.Datasets.S125** | S-125 marine aids to navigation reader (with typed AtoN projection and xlink-resolved status), XSLT portrayal of status indications plus AtoN symbology via the S-101 Lua rules, validation pack. |
| **EncDotNet.S100.Datasets.S127** | S-127 marine resources and services reader, Lua portrayal pipeline, validation pack. |
| **EncDotNet.S100.Datasets.S128** | S-128 catalogue of nautical products reader (with typed `DataModel` projection), XSLT portrayal, validation pack. |
| **EncDotNet.S100.Datasets.S129** | S-129 under keel clearance reader, XSLT portrayal pipeline, validation pack. |
| **EncDotNet.S100.Datasets.S131** | S-131 marine harbour infrastructure reader, Lua portrayal pipeline (GML+Lua hybrid), validation pack. |
| **EncDotNet.S100.Datasets.S201** | S-201 aids to navigation information (IALA) reader, XSLT portrayal pipeline, typed AtoN inventory data model, validation pack. |
| **EncDotNet.S100.Datasets.S411** | S-411 sea ice reader, XSLT portrayal pipeline, validation pack. |
| **EncDotNet.S100.Datasets.S412** | S-412 marine weather warnings reader (draft specification), typed warnings model, XSLT portrayal, validation pack. |
| **EncDotNet.S100.Datasets.S421** | S-421 route plan reader, XSLT portrayal pipeline, validation pack. |
| **EncDotNet.S100.Datasets.S57** | Legacy S-57 ENC reader, S-65 Annex B/C forward (S-57 → S-101/S-401) and reverse (S-101 → S-57) translators with diagnostics, native IHO S-58 Ed 8.0.0 validation pack (`S58Rules`), and `CATALOG.031` exchange-set verification. |
| **EncDotNet.S100.Datasets.Grib** | Managed GRIB2 decoder for wind and wave grids: regular latitude/longitude grids, analysis, forecast and time-interval products, and simple, complex, spatially differenced, JPEG 2000 and PNG packing with bitmaps. Indexes fields on open, decodes on demand, and reads a whole file (or appended files) into a weather grid set. Drawn by `GribDatasetProcessor` in Datasets.Pipelines. No native dependencies. Not for navigation. |
| **EncDotNet.S100.Datasets.NetCdf** | Managed NetCDF-CF reader for wind and wave grids: NetCDF-3 (classic, 64-bit offset) and NetCDF-4 (on PureHDF, deflate and shuffle), with the CF interpretation that builds a weather grid set. Drawn by `NetCdfDatasetProcessor` in Datasets.Pipelines. Not for navigation. |
| **EncDotNet.S100.Datasets.Weather** | Shared in-memory model for GRIB2 and NetCDF-CF weather grids: the canonical parameter table, normalisation to the coverage grid order, an `ICoverageSource` with lazily decoded time steps, overview levels and speed and direction derived from U and V, and the code-defined weather styles (fills, barbs, arrows, isobars and isotherms). Also holds the WPC coded surface bulletin (`CODSUS`) reader and surface analysis model, and the styles for surface analyses and tropical cyclones. Not for navigation. |
| **EncDotNet.S100.Datasets.Cap** | CAP 1.2 marine weather warnings: one CAP alert, an Atom feed of them, or the NWS GeoJSON from `api.weather.gov/alerts`. Polygons, circles and NWS marine zone codes (resolved against a bundled, simplified NWS marine zone layer) become outlines, drawn while in force with hatching and outlines by severity. Drawn by `CapDatasetProcessor` in Datasets.Pipelines. Not for navigation. |
| **EncDotNet.S100.Datasets.TropicalCyclones** | Tropical cyclone advisories from NHC's GIS shapefile zips: the storm, the advisory, every forecast point with its intensity and 34/50/64 kt radii by quadrant, the cone (split at 72 hours) and the past track. Loaded by `TropicalCycloneDatasetProcessor` in Datasets.Pipelines under the format name `TC`. Not for navigation. |
| **EncDotNet.S100.Datasets.Aml** | SoundCharts' own portrayal of NATO Additional Military Layers (AML) cells read with EncDotNet.S57: dash-dot lines on a halo, unfilled ticked areas, framed point symbols and italic labels across RAL, CLB, MFF, ESB, and AML 3.0 NCD/LND classes, on the *Additional military layers* display plane. Not the official AML portrayal; never used for depths or route checks. Not for navigation. |
| **EncDotNet.S100.Datasets.Pipelines** | Per-spec `IDatasetProcessor` implementations, `DatasetPipelineFactory`, `ExchangeSetLoader`, `S101ExchangeSetValidation`, headless pick and coverage query services (`FileDatasetCatalog`, `IdentifyFeaturesService`, `SampleCoverageService`, `DescribeFeatureService`), the S-98 interoperability authority, and passage-check data sources over loaded datasets. Also registers AML and the weather formats (`WeatherProducts`: GRIB2, NetCDF, CAP, `CODSUS` surface analyses and `TC` tropical cyclones) with their processors. |

### Navigation

| Package | Description |
|---|---|
| **EncDotNet.S100.Navigation** | Route planning (`RoutePlanner`, `NavigabilityGrid`, `NavigableSnap`), leg ETAs, tidal-gate timing checks (`TimingCheck`) and `RouteChecker` (chart, navigational warnings, regulated areas, under-keel clearance from S-102/S-101 plus S-104 or predicted water level, forecast wind, waves and tropical cyclone wind radii). Depends only on Core. See [Route planning and navigability](docs/route-planning.md) and [How a route check works](docs/how-a-route-check-works.md). |
| **EncDotNet.S100.Routes.Rtz** | RTZ route plan reader and writer (IEC 61174 Annex S, versions 1.0, 1.1 and 1.2), keeping unknown attributes and vendor extensions for round trips. Depends only on Core. |
| **EncDotNet.S100.Tides** | Harmonic tide prediction at a station: height at a time, a series at a fixed step, and high and low waters, for NOAA's 37 standard constituents and the 83 further ones it lists at some stations. Equilibrium arguments and node factors from Schureman (SP 98). No dependencies. Not for navigation. |
| **EncDotNet.S100.Tides.Stations** | Tide station catalogue for `EncDotNet.S100.Tides`: NOAA CO-OPS reference and subordinate stations with constituents, offsets and datums (MLLW, MLW, MHW, MHHW, LAT, HAT), a cheap check for newer NOAA data, an offline JSON cache that is also the format for your own stations, stations near a point or in a box, and predictions on an S-100 vertical datum with their provenance. Not for navigation. |

The **EncDotNet.S100.Datasets.S129.Fusion** library (project reference,
not published to NuGet) is a purely additive cross-product helper that
fuses an S-129 under-keel-clearance plan with the typed S-102, S-104,
and S-421 datasets it references and exposes a time-indexed view over
the plan.

### Renderers

| Package | Description |
|---|---|
| **EncDotNet.S100.Rendering.Scene** | The backend-neutral vector scene: lowers a portrayal display list into resolved paint operations that any rendering backend can draw. Depends only on Core and Portrayals. |
| **EncDotNet.S100.Renderers.Skia** | Coverage and vector rendering to [SkiaSharp](https://github.com/mono/SkiaSharp) bitmaps. |
| **EncDotNet.S100.Rendering.Engine** | The tile compositor behind the viewer's map and `s100 render`, `tiles` and `mcp serve`: the Web Mercator tile grid, raster tile jobs on a work scheduler, memory and disk tile caches, and coverage clipping and overlap suppression between chart cells. No Mapsui or UI dependency. |
| **EncDotNet.S100.Renderers.Mapsui** | Rendering of S-100 data into [Mapsui](https://mapsui.com/) map layers with CRS projection, plus dynamic-feature-source renderers (own-ship hull + arrowhead, AIS-target hull + per-class palette, default disc/line/polygon fallback). |
| **EncDotNet.S100.Renderers.Mapsui.Avalonia** | Connects an S-100 map session to an Avalonia `MapControl`: a ready-made map control, redraws on the UI thread, pointer picking and PNG capture. |

### Dynamic feature sources

| Package | Description |
|---|---|
| **EncDotNet.S100.DynamicSources.Ais** | Decoder-agnostic AIS dynamic feature source: per-MMSI cache, ITU-R M.1371-aligned aging, projection to `DynamicFeature` with sentinel-collapsed motion. See [its README](src/EncDotNet.S100.DynamicSources.Ais/README.md) and [AIS vessel tracking](docs/ais-tracking.md). |
| **EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo** | Driver implementing `IAisMessageSource` over [aisstream.io](https://aisstream.io)'s WebSocket protocol, for aisstream.io (which needs an API key and shuts down on 31 December 2026) or another service that speaks it. BCL-only (no third-party AIS or WebSocket deps). See [its README](src/EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo/README.md). |
| **EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters** | Driver implementing `IAisMessageSource` over the [Open Waters](https://openwaters.io/ais/) AIS stream, a third-party service that needs no key. BCL-only. See [its README](src/EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters/README.md). |
| **EncDotNet.S100.DynamicSources.Ndbc** | NOAA NDBC buoy and C-MAN observations as a dynamic feature source: station table, `realtime2` parser, viewport-gated polling with backoff and ageing, and a station-model glyph (wind barb and wave height) built with the portrayal toolkit. Not for navigation. See [its README](src/EncDotNet.S100.DynamicSources.Ndbc/README.md). |
| **EncDotNet.S100.DynamicSources.Nmea** | Own-ship wind, water and air temperature and pressure from NMEA 0183 as a dynamic feature source: true wind from `MWD` or derived from apparent wind and the vessel's motion, drawn as a wind barb next to own ship; relative wind labelled as such. Not for navigation. See [its README](src/EncDotNet.S100.DynamicSources.Nmea/README.md). |
| **EncDotNet.S100.Nmea** | Minimal NMEA 0183 reader: checksums, talker-agnostic `MWV`, `MWD`, `MTW`, `XDR`, `HDT`, `HDG`, `VHW`, `RMC` and `VTG`, true wind from apparent, and stream, replay-file, TCP and UDP line sources. See [its README](src/EncDotNet.S100.Nmea/README.md). |

### MCP server

These ship in the repository but are **not currently published to
NuGet** — consume them via project reference (or through the viewer).

| Project | Description |
|---|---|
| **EncDotNet.S100.Mcp.Tools** | Transport-agnostic logic of the Model Context Protocol tools: listing datasets, describing features, spatial queries, coverage sampling, session changes and the Library. See [its README](src/EncDotNet.S100.Mcp.Tools/README.md). |
| **EncDotNet.S100.Mcp** | Hosts the `Mcp.Tools` surface, plus host tools such as `render_to_image` and the tide tools, over Streamable HTTP (bound to `127.0.0.1` by default, with no authentication of its own) or standard input and output. SoundCharts and `s100 mcp serve` use it; `s100 mcp serve --transport http` adds a bearer token and an origin check. See [its README](src/EncDotNet.S100.Mcp/README.md) and the [MCP server guide](docs/mcp-server.md). |

## Building

You need the .NET 10 SDK; `global.json` pins the feature band.

```sh
dotnet build
```

Running the viewer:

```sh
dotnet run --project src/EncDotNet.S100.Viewer
```

Pre-built per-platform binaries are attached to every
[release](https://github.com/philliphoff/EncDotNet.S100/releases).
The macOS DMG is Developer-ID signed and Apple-notarized; the Windows
`.exe` is Authenticode-signed via Azure Trusted Signing. Windows
ships as architecture-tagged `zip` archives and Linux as
architecture-tagged `tar.gz` archives. The standalone `s100`
command-line tool is also attached per platform as
`s100-<version>-<rid>` (`.zip` on Windows, `.tar.gz` on macOS/Linux);
see [docs/cli.md](docs/cli.md) for install instructions. The
`ghcr.io/philliphoff/s100` container image is built from the Linux
archives; [`tools/EncDotNet.S100.Cli/docker/build-local.sh`](https://github.com/philliphoff/EncDotNet.S100/blob/main/tools/EncDotNet.S100.Cli/docker/build-local.sh)
builds it from a working tree.

Every release archive, NuGet package and container image has a GitHub build
provenance attestation. Check one with `gh attestation verify <file> --repo
philliphoff/EncDotNet.S100`; see
[Verify a download](docs/cli.md#verify-a-download).

## Observability

The libraries are instrumented with `Microsoft.Extensions.Logging`,
`System.Diagnostics.ActivitySource`, and
`System.Diagnostics.Metrics.Meter`, and the viewer ships an
OpenTelemetry OTLP exporter configured by the standard `OTEL_*`
environment variables. The fastest way to see logs, traces, and
metrics is the bundled .NET Aspire host:

```sh
dotnet run --project src/EncDotNet.S100.AppHost
```

See [`docs/observability.md`](docs/observability.md) for the span
tree, metrics catalogue, and alternative recipes (standalone Aspire
dashboard, Jaeger).

## License

This project is licensed under the [MIT License](https://github.com/philliphoff/EncDotNet.S100/blob/main/LICENSE).
