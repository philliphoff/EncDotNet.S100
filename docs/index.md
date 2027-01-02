# EncDotNet.S100 documentation

EncDotNet.S100 reads, validates and portrays IHO S-100 nautical data in .NET.
It includes:

- **.NET libraries** that read each supported product, run its portrayal
  catalogue and render the result to an image or an interactive map.
- **SoundCharts**, a desktop viewer for macOS, Windows and Linux, with its own
  text in [several languages](../src/EncDotNet.S100.Viewer/README.md#ui-language).
- **`s100`**, a command-line tool that inspects, validates, renders and
  converts datasets, checks routes, predicts tides, and serves datasets as map
  tiles, S-100 feeds and MCP tools. It's also published as a container image.
- **An MCP server** that gives AI agents access to datasets, in SoundCharts or
  from `s100`.

## Get started

[Getting started](getting-started.md) has a quickstart for each of these:

- [Open a dataset in the desktop app](getting-started.md#desktop-app)
- [Read and render a dataset from .NET](getting-started.md#net-library)
- [Render a dataset from the command line](getting-started.md#command-line-tool)
- [Serve charts to a web map or GIS](scenarios/serve-chart-tiles.md)

## Supported products

| Standard | Subject | Reader / Encoding | Feature catalogue & portrayal | Validation pack | S-57 translation / derivation | Library |
|---|---|---|---|---|---|---|
| **S-101** | Electronic Navigational Charts | ISO 8211 | Bundled FC & PC (Ed 2.0.0, 2.1.0); Lua (Part 9A) | ✅ (S-158:100 & S-158:101) | S-57 → S-101 & S-101 → S-57 (S-65 Annex B/C) | [Datasets.S101](../src/EncDotNet.S100.Datasets.S101/README.md) |
| **S-102** | Bathymetric Surfaces | HDF5 | Bundled FC & PC; Coverage (Lua) | ✅ | — | [Datasets.S102](../src/EncDotNet.S100.Datasets.S102/README.md) |
| **S-104** | Water Level Information | HDF5 | Bundled FC; SoundCharts portrayal (Ed 2.0.0 defines no PC) | ✅ (gridded & stations) | — | [Datasets.S104](../src/EncDotNet.S100.Datasets.S104/README.md) |
| **S-111** | Surface Currents | HDF5 | Bundled FC & PC; Coverage arrows | ✅ (gridded & stations) | — | [Datasets.S111](../src/EncDotNet.S100.Datasets.S111/README.md) |
| **S-122** | Marine Protected Areas | GML | Bundled FC & PC; Lua | ✅ | — | [Datasets.S122](../src/EncDotNet.S100.Datasets.S122/README.md) |
| **S-123** | Marine Radio Services | GML | Bundled FC & PC; Lua (Part 9A) | ✅ | — | [Datasets.S123](../src/EncDotNet.S100.Datasets.S123/README.md) |
| **S-124** | Navigational Warnings | GML | Bundled FC & PC; XSLT | ✅ | — | [Datasets.S124](../src/EncDotNet.S100.Datasets.S124/README.md) |
| **S-125** | Marine Aids to Navigation | GML | Bundled FC & PC (XSLT status flags) + S-101 Lua AtoN projection | ✅ | AtoN portrayal projection onto S-101 Lua rules | [Datasets.S125](../src/EncDotNet.S100.Datasets.S125/README.md) |
| **S-127** | Marine Resources & Services | GML | Bundled FC & PC; Lua | ✅ | — | [Datasets.S127](../src/EncDotNet.S100.Datasets.S127/README.md) |
| **S-128** | Catalogue of Nautical Products | GML | Bundled FC & PC; XSLT | ✅ | — | [Datasets.S128](../src/EncDotNet.S100.Datasets.S128/README.md) |
| **S-129** | Under Keel Clearance Management | GML | Bundled FC & PC; XSLT | ✅ | — | [Datasets.S129](../src/EncDotNet.S100.Datasets.S129/README.md) |
| **S-131** | Marine Harbour Infrastructure | GML | Bundled FC & PC; Lua (Part 9A; no headless PNG) | ✅ | — | [Datasets.S131](../src/EncDotNet.S100.Datasets.S131/README.md) |
| **S-201** | Aids to Navigation Information (IALA) | GML | Bundled FC & PC; XSLT | ✅ | — | [Datasets.S201](../src/EncDotNet.S100.Datasets.S201/README.md) |
| **S-401** *(IEHG)* | Inland ENC | ISO 8211 (`S101Dataset`) | Bundled IEHG FC & draft PC (Ed 1.3.0); Lua (Part 9A) | — (`null`) | Target of S-57 IENC (`PRSP` = 10) translation | [Specifications/content/S401](../src/EncDotNet.S100.Specifications/content/S401/README.md) |
| **S-411** | Sea Ice Information | GML | Bundled FC & PC; XSLT | ✅ | — | [Datasets.S411](../src/EncDotNet.S100.Datasets.S411/README.md) |
| **S-412** *(draft)* | Marine Weather Warnings | GML | Bundled FC & PC; XSLT | ✅ | — | [Datasets.S412](../src/EncDotNet.S100.Datasets.S412/README.md) |
| **S-421** | Route Plans | GML | Bundled FC & PC; XSLT | ✅ | — | [Datasets.S421](../src/EncDotNet.S100.Datasets.S421/README.md) |
| **S-57** *(legacy)* | Electronic Navigational Charts (Ed 3.1) | S-57 ISO 8211 | Portrayed via S-101 (maritime) or S-401 (IENC) Lua pipeline (not S-52) | ✅ (native S-58 Ed 8.0.0) | Translates to S-101 or S-401 (`S57ToS101Translator`) | [Datasets.S57](../src/EncDotNet.S100.Datasets.S57/README.md) |
| **AML** *(NATO, non-S-100)* | Additional Military Layers | S-57 ISO 8211 (`PRSP` 51–57) | SoundCharts overlay portrayal (RAL, CLB, MFF, ESB, NCD/LND; no headless PNG; not for navigation) | — (`null`) | Read directly via `EncDotNet.S57`; never translated to S-101 | [Datasets.Aml](../src/EncDotNet.S100.Datasets.Aml/README.md) |

The same pipeline reads weather data that isn't S-100 and isn't for
navigation, and draws it with its own styles. See
[Show wind and waves on the chart](weather.md).

| Data | Formats | Library |
|---|---|---|
| Forecast and analysis grids | GRIB2 | [Datasets.Grib](../src/EncDotNet.S100.Datasets.Grib/README.md) |
| Forecast and analysis grids | NetCDF-3 and NetCDF-4 with CF conventions | [Datasets.NetCdf](../src/EncDotNet.S100.Datasets.NetCdf/README.md) |
| Marine weather warnings | CAP 1.2, NWS alerts GeoJSON | [Datasets.Cap](../src/EncDotNet.S100.Datasets.Cap/README.md) |
| Tropical cyclones | NHC advisory GIS shapefile zips | [Datasets.TropicalCyclones](../src/EncDotNet.S100.Datasets.TropicalCyclones/README.md) |
| Surface analyses | WPC coded surface bulletins (`CODSUS`) | [Datasets.Weather](../src/EncDotNet.S100.Datasets.Weather/README.md#surface-analyses) |
| Buoy and coastal station observations | NOAA NDBC, fetched live | [DynamicSources.Ndbc](../src/EncDotNet.S100.DynamicSources.Ndbc/README.md) |
| Own-ship wind | NMEA 0183 | [DynamicSources.Nmea](../src/EncDotNet.S100.DynamicSources.Nmea/README.md) |
| Live vessel targets | AIS (Open Waters, aisstream.io or custom driver) | [DynamicSources.Ais](../src/EncDotNet.S100.DynamicSources.Ais/README.md) |

## How the pieces fit

Each dataset goes through the same stages. A product-specific reader decodes
the file, the product's portrayal catalogue turns its features into drawing
instructions, and a renderer draws them. The viewer, the CLI and the library
all use this pipeline.

```mermaid
flowchart LR
  A[Dataset file<br/>ISO 8211 / HDF5 / GML] --> B[Reader]
  B --> C[Portrayal<br/>Lua or XSLT]
  C --> D[Drawing instructions]
  D --> E[Renderer<br/>Skia / Mapsui]
```

## Guides

**Working with data**

- [Loading datasets](loading-datasets.md): files, folders, ZIPs, exchange sets,
  S-101 updates, disposal ordering, and shared catalogue caching.
- [Reading product data](reading-product-data.md): each product's features,
  typed models, grids and time series.
- [Headless feature inspection and spatial queries](headless-api.md): zero-Skia
  dependency graph, feature representations, spatial picking, and S-98 queries.
- [Reading protected exchange sets](protected-exchange-sets.md): S-100 Part 15
  permits, decryption and signature verification.
- [Validating datasets in C#](validation.md): single-cell and exchange-set
  validation (`CATALOG.XML` and `CATALOG.031`), product caveats, and custom
  rules.
- [Custom catalogues and validation](catalogues-and-validation.md): use your own
  feature and portrayal catalogues.
- [Bringing S-57 into the pipeline](s57-to-s101.md): S-58 validation, S-57 to
  S-101/S-401 translation, and `S57TranslationDiagnostics`.
- [Converting S-101 to S-57](s101-to-s57.md): write S-101 data as S-57 cells for
  testing and S-57-only tools, following S-65 Annex C.
- [Converting an NIS to S-57](nis-to-s57.md): read an Esri ArcGIS Maritime S-57
  NIS from a file geodatabase and write its cells as S-57 cells.
- [S-57 and ISO 8211 libraries](../external/EncDotNet/docs/index.md): read S-57
  cells, update cells and exchange sets, and ISO 8211 files, with EncDotNet.
- [SoundCharts for ArcGIS](../external/EncDotNet.ArcGIS/docs/index.md): show
  S-100 charts in ArcGIS Pro, with the add-in built on these libraries.
- [Route planning and navigability](route-planning.md): navigability grids,
  snapping stops to navigable water, A* route planning around hazards,
  regulated areas, warnings, weather and directed traffic lanes, surgical
  route repair, alternatives and bottleneck diagnostics.
- [Route checks and under-keel clearance](route-checks.md): what each route
  finding means, UKC and confidence, wind, wave and tropical cyclone checks,
  and the RTZ and S-421 route formats.
- [How a route check works](how-a-route-check-works.md): which dataset feeds
  each check, the time and keel rules, the verdict and each check's status.
- [AIS vessel tracking](ais-tracking.md): live AIS targets (Open Waters,
  aisstream.io, local NMEA `!AIVDM`/`!AIVDO`, and gRPC add-ins), multi-source target
  tracking, dead reckoning, CPA/TCPA encounters, headless and Mapsui
  rendering, and writing custom AIS drivers.

**Tasks**

- [Render S-102 to PNG](scenarios/render-s102-to-png.md)
- [Inspect S-124 warnings](scenarios/inspect-s124-warnings.md)
- [Compose S-101 and S-102](scenarios/compose-s101-s102.md)
- [Find when the tide is above a height](scenarios/tide-above-a-height.md)
- [Find slack water in a pass](scenarios/slack-water-in-a-pass.md)
- [Serve charts to a web map or GIS](scenarios/serve-chart-tiles.md): XYZ
  tiles, WMTS and WMS from a folder of charts, for MapLibre, Leaflet and QGIS.
- [Show wind and waves on the chart](weather.md): GRIB2 and NetCDF forecasts,
  CAP warnings, NHC tropical cyclones, WPC surface analyses, NDBC buoys and
  own-ship wind, which aren't for navigation.
- [Run s100 in Docker](docker.md): serve tiles from a mounted folder, prebuilt
  tiles on a small computer, and the MCP tools over standard input and output
  or HTTP.

**Rendering and integration**

- [Add S-100 data to a Mapsui app](mapsui-app.md): interactive maps in
  Avalonia and other Mapsui hosts.
- [Render images and map tiles](embedding-the-renderer.md): tiles and images
  without a map, and rendering your own display lists.
- [Observability](observability.md): logs, traces and metrics.
- [MCP server](mcp-server.md): the tools exposed to AI agents.

## Reference

- [API reference](../api/index.md)
- [Top APIs](top-apis.md): the main entry points in each package.
- [Typed data models](typed-data-models.md): typed views over feature
  attributes.
- [Command-line rendering](cli.md): every `s100` command and option.
- [S-100 feed format](s100-feed-format.md) and
  [local collection manifests](local-collection-manifest.md): the JSON formats
  the viewer's Library reads.
- [Privacy](privacy.md): what SoundCharts sends and keeps, and what happens to
  a feedback report.
- [What's new](whats-new.md)

## Contributing

- [Contribution guide](../CONTRIBUTING.md)
- [C# coding style](coding-style.md)
- [Documentation style](docs-style.md)
- [Translations](translations.md): how SoundCharts is translated, and how to
  correct a translation or add a language.
- Design notes, in [`docs/design/`](design/s98-interoperability.md), record the
  rationale behind shipped subsystems. Start with
  [S-98 interoperability](design/s98-interoperability.md) and
  [dynamic feature sources](design/dynamic-feature-source.md).
