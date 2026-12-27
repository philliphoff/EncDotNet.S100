# Top APIs

This page lists the main public entry points in each EncDotNet.S100 package.
For every type and member, see the [API reference](../api/index.md).

Start with the `EncDotNet.S100` facade package. It covers opening, reading,
validating and rendering a dataset with the bundled catalogues. Use the
per-product and lower-level packages when you need your own catalogue wiring
or more control over the pipeline.

## EncDotNet.S100

| API | Use it to |
|---|---|
| `S100Dataset.Open(path)` | Open a dataset file and detect its product specification. |
| `S100Dataset.OpenAsync(source, relativePath)` | Open a dataset inside an `IAssetSource`, such as a folder or a ZIP. |
| `S100ExchangeSet.OpenAsync(...)` | Open an exchange set from a folder, a `CATALOG.XML` or a ZIP, with S-101 updates applied. |
| `WithDecryption(keys)` | Decrypt an S-100 Part 15 protected exchange set. |
| `S100FeatureCatalogue.Bundled(spec)` | Read decoded features using the bundled feature catalogue. |
| `PngS100DatasetRenderer.RenderAsync(...)` | Render a dataset, or a list of `S100Layer` values, to PNG bytes. |
| `S100RendererOptions`, `S100CompositeOptions` | Set image size, palette, scale, time step and, for composites, the viewport and mariner settings. |
| `Validate()` | Run the product's bundled validation rules. |

[Getting started](getting-started.md#net-library) shows these together, and
[Loading datasets](loading-datasets.md) covers the open methods in detail.

## EncDotNet.S100.Core

- `IAssetSource`, with `FileSystemAssetSource`, `ZipAssetSource` and
  `CachingAssetSource`: where datasets, catalogues and support files are read
  from.
- `CoveragePipeline` and `VectorPipeline`: the portrayal pipelines.
- `DrawingInstruction` and its subclasses: the pipeline output.
- `MarinerSettings`, `Viewport` and `BoundingBox`.
- `ValidationRuleSet<TModel>` and `ValidationFinding`: validation building
  blocks.
- `ProjectionDiagnostic` and `GeoPosition`: shared types for the typed data
  models. See [Typed data models](typed-data-models.md).
- `IDynamicFeatureSource`, `DynamicFeature`, `DynamicFeatureTracker<TInbound>`,
  `IStartableDynamicSource`, `IPausableDynamicSource` and
  `IAreaFilteredDynamicSource`: push-driven live feature sources.

## EncDotNet.S100.ExchangeSets

- `ExchangeSet.OpenAsync(source)`: open an exchange set's `CATALOG.XML`
  through an `IAssetSource`, then read its files with `FetchDatasetAsync` and
  `FetchSupportFileAsync`.
- `ExchangeCatalogueReader`: parse a catalogue directly.
- `ExchangeSetVerifier`: verify digital signatures and checksums.
- `EncDotNet.S100.ExchangeSets.Protection`: S-100 Part 15 protection.
  `PermitSignatureVerifier`, `PermitStore`, `PermitKeyProvider` and
  `DecryptingAssetSource` read protected data; `Part15Signer`, `PermitFileWriter` and `DataPermit`
  create it. See [Reading protected exchange sets](protected-exchange-sets.md).

## EncDotNet.S100.Datasets.Pipelines

- `DatasetPipelineFactory`: detect a file's product specification and create
  its `IDatasetProcessor`, including S-101 and S-57 update application.
- `ExchangeSetLoader`: load every dataset in an exchange set.
- `CatalogRouteCheckSources`, `RouteCheckSourceCache` and `FleetPassages`:
  build and cache the `RouteCheckSources` bundle for route planning and route
  checks, and slice a fleet vessel's remaining passage with its profile limits.
- `SourceRegistry`, `S100Sources` (`OpenWaters`, `AisStream`,
  `NdbcObservations`, `NmeaWeather`) and `DynamicSourceProcessor`: register live sources and host
  them as dataset processors.

## EncDotNet.S100.Datasets.S101

- `S101Dataset.Open(...)` and `S101Dataset.OpenWithUpdates(...)`: read an
  ISO 8211 base cell, with or without its updates.
- `S101LuaPortrayal.CreateRuleExecutor(...)`: runs the S-101 Lua (S-100
  Part 9A) rules of a `VectorPortrayalCatalogue` (`EncDotNet.S100.Portrayals`)
  through Core's generic Lua host, with the S-101 anchor provider, mask-aware
  spatial references and `SAFCON` transform.

## EncDotNet.S100.Datasets.S102, S104 and S111

- `S102DatasetReader`, `S104DatasetReader` and `S111DatasetReader`: read an
  `IHdf5File`. Open one with `PureHdfFile` from `EncDotNet.S100.Hdf5.PureHdf`.
- `S102CoverageSource`, `S104CoverageSource` and `S111CoverageSource`: grid
  and time-step access for the coverage pipeline.

## GML product packages

- `SxxxDataset.Open(path)` or `SxxxDataset.Open(stream)` for S-122, S-124,
  S-125, S-127, S-128, S-129, S-131, S-201, S-411, S-412 and S-421.
- A typed data model for each, built with
  `Sxxx{Root}.From(dataset, out diagnostics)`, for example `S421RoutePlan` and
  `S124NavigationalWarning`. See [Typed data models](typed-data-models.md).
- `S421DatasetWriter`: write a typed S-421 route as GML. See the
  [S-421 package README](../src/EncDotNet.S100.Datasets.S421/README.md#write-a-dataset).

## Weather packages

Weather data isn't S-100 data and isn't for navigation. `S100Dataset.Open`
and `DatasetPipelineFactory` detect and draw all of these; use the readers
below for the data itself. See [Show wind and waves on the chart](weather.md).

- `GribWeatherDataset.Open(path)` (`EncDotNet.S100.Datasets.Grib`) and
  `NetCdfWeatherDataset.Open(path)` (`EncDotNet.S100.Datasets.NetCdf`): read a
  GRIB2 or NetCDF-CF file into a `WeatherGridSet`. `GribFile.Open(path)`
  lists a GRIB2 file's fields.
- `WeatherGridSet` and `WeatherCoverageSource`
  (`EncDotNet.S100.Datasets.Weather`): the shared grid model and its coverage
  source for drawing, sampling and picking.
- `CapReader.Read(path)` (`EncDotNet.S100.Datasets.Cap`): read a CAP alert, an
  Atom feed of them or NWS alerts GeoJSON.
- `NhcAdvisoryReader.Read(path)` (`EncDotNet.S100.Datasets.TropicalCyclones`):
  read an NHC tropical cyclone advisory.
- `CodedSurfaceBulletinReader.Read(path)` (`EncDotNet.S100.Datasets.Weather`):
  read a WPC coded surface bulletin.

## EncDotNet.S100.Datasets.S57

- `S57ToS101Translator`: translate an S-57 cell into the S-101 model. See
  [Bringing S-57 into the pipeline](s57-to-s101.md).
- `S57ExchangeSetVerification`: check the CRCs of an S-57 or S-63 exchange
  set.

## Catalogues

- `FeatureCatalogueReader` and `FeatureCatalogueManager`
  (`EncDotNet.S100.Features`): S-100 Part 5 feature catalogues.
- `PortrayalCatalogueReader` and `PortrayalCatalogueManager`
  (`EncDotNet.S100.Portrayals`): S-100 Part 9 portrayal catalogues.
- `VectorPortrayalCatalogue` (`EncDotNet.S100.Portrayals`): the catalogue of
  every vector product, XSLT (Part 9) or Lua (Part 9a). `SelectEngine` picks
  the engine and entry rule from the rule files' `fileFormat`.
- `VesselPortrayal` (`EncDotNet.S100.Portrayals.Application`): code-defined
  S-100 Part 9 portrayal for own-ship and AIS vessel targets.
- `Specification` (`EncDotNet.S100.Specifications`): the bundled official
  catalogues.

See [Custom catalogues and validation](catalogues-and-validation.md).

## Navigation and route planning

- `RoutePlanner.Plan`, `RoutePlanner.Repair`, `NavigabilityGrid.Build` and
  `NavigableSnap.Snap` (`EncDotNet.S100.Navigation`): build navigability grids,
  snap stops to navigable water, plan routes around land, shoals, hazards,
  regulated areas, warnings, forecast weather/cyclones and directed traffic
  lanes, and surgically repair existing routes. See
  [Route planning and navigability](route-planning.md).
- `RouteChecker`, `ChartCheck`, `AreaCheck`, `WarningCheck`, `ClearanceCheck`,
  `WeatherCheck`, `TimingCheck`, `VoyageRiskEvaluator` and `VoyageRiskDelta`
  (`EncDotNet.S100.Navigation`): check a `PassagePlan` against loaded datasets,
  tides and weather, and continuously diff underway passage risks. See
  [How a route check works](how-a-route-check-works.md),
  [Route checks and under-keel clearance](route-checks.md) and
  [Fleet and voyage monitoring](fleet-monitoring.md).
- `WaterLevelSnapshot`, `WaterLevelPeriodMinimum`, `WaterLevelPeriodMaximum`
  and `ClearanceDatumCheck` (`EncDotNet.S100.Navigation`): instant and period
  water-level fields (`IWaterLevelField`) and vertical-clearance adjustments
  shared by route planning, route checks and picking.
- `RtzReader`, `RtzWriter` and `ToPassagePlan` (`EncDotNet.S100.Routes.Rtz`):
  read and write IEC 61174 Annex S RTZ routes (1.0, 1.1 and 1.2) and convert
  them to a `PassagePlan`.

## Dynamic feature sources, target tracking and AIS

- `AggregatedAisFeatureSource`, `AisDynamicFeatureSource`,
  `NmeaAisMessageSource`, `IAisMessageSource`, `IAisSubscription`,
  `AisSubscriptionRequest`, `AisPositionReport` and `AisStaticVoyageData`
  (`EncDotNet.S100.DynamicSources.Ais`): track live AIS targets from one or
  more prioritized feeds (including built-in NMEA `!AIVDM`/`!AIVDO`), merge
  static and voyage data, dead-reckon targets and evaluate own-ship encounters.
- `TargetTracker`, `TargetKinematics`, `EncounterAnalyzer`,
  `EncounterThresholds` and `EncounterAlertTracker` (`EncDotNet.S100.Tracking`):
  source-agnostic multi-feed target fusion, past-track history, WGS-84 dead
  reckoning and CPA/TCPA/BCR/COLREGs encounter analysis.
- `FleetMonitor`, `FleetDefinition`, `VesselProfile`, `ImoNumber`, `VesselKey`,
  `VoyageMonitor`, `VoyageAssignment`, `FleetAlertMonitor` and
  `FleetAlertOptions` (`EncDotNet.S100.Tracking`): IMO-primary fleet rosters,
  MMSI auto-binding and reflagging, voyage adherence with Schmitt-trigger
  hysteresis, and proactive fleet and voyage alerts.
- `OpenWatersMessageSource` and `OpenWatersOptions`
  (`EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters`): WebSocket driver
  for the Open Waters AIS stream, which needs no key.
- `AisStreamIoMessageSource` and `AisStreamIoOptions`
  (`EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo`): WebSocket driver
  for aisstream.io and services that speak its protocol. Both drivers use
  `ClientWebSocketTextTransport` (`EncDotNet.S100.DynamicSources.Ais`).
- `GrpcAisMessageSource` and `AisEndpointProbe` (`EncDotNet.S100.Addins.Ais`),
  with `AddinDiscovery`, `AddinHostManager` and `OutOfProcAddinHost`
  (`EncDotNet.S100.Addins.Host`): out-of-process and remote gRPC AIS add-ins.
- `AddinFleetFeed` (`EncDotNet.S100.Addins.Fleet`): synchronise read-only
  fleets, vessel profiles and voyage assignments from `fleet.provider.v1`
  add-ins or remote HTTPS endpoints.
- `GrpcSonarSource` and `SonarEndpointProbe` (`EncDotNet.S100.Addins.Sonar`):
  the same for a sonar's pings.
- `NdbcObservationSource` (`EncDotNet.S100.DynamicSources.Ndbc`),
  `NmeaWeatherSource` (`EncDotNet.S100.DynamicSources.Nmea`) and `NmeaDecoder`
  (`EncDotNet.S100.Nmea`): live buoy observations and NMEA 0183 instrument
  streams.

See [AIS vessel tracking](ais-tracking.md) and
[Fleet and voyage monitoring](fleet-monitoring.md).

## Renderers

- `SkiaDisplayListRenderer`, `HeadlessVectorRenderer` and
  `HeadlessCompositeRenderer` (`EncDotNet.S100.Renderers.Skia`): headless
  rendering to images.
- `VectorScene` and `VectorSceneBuilder` (`EncDotNet.S100.Rendering.Scene`):
  the backend-neutral scene that every renderer draws.
- `AddS100` and `AddS100Mapsui` (`EncDotNet.S100.Renderers.Mapsui`), and
  `S100MapControl` (`EncDotNet.S100.Renderers.Mapsui.Avalonia`): interactive
  maps.

See [Render images and map tiles](embedding-the-renderer.md) and
[Add S-100 data to a Mapsui app](mapsui-app.md).

## Backends

- `PureHdfFile` (`EncDotNet.S100.Hdf5.PureHdf`): managed HDF5 reader.
- `LuaCSharpLuaEngine` (`EncDotNet.S100.Scripting.LuaCSharp`): the default Lua
  engine for S-100 Part 9A portrayal rules.
- `MoonSharpLuaEngine` (`EncDotNet.S100.Scripting.MoonSharp`): the previous Lua
  engine, selectable with `LuaEngineKind.MoonSharp`.
- `LuaEngineFactory` (`EncDotNet.S100`): creates either engine for a
  `LuaEngineKind`.
- `ProjNetCrsTransformFactory` (`EncDotNet.S100.Crs.ProjNet`): coordinate
  reference system transforms for projected grids.

## Versions and supported surface

The supported surface of each package is the set of types its README
documents. `internal` and undocumented types can change at any time.

All `EncDotNet.S100.*` packages share one version, taken from the release tag.
Versions follow [Semantic Versioning](https://semver.org/). Below `1.0.0`, the
API is still settling: a minor version can include breaking changes, and the
release notes list them. From `1.0.0`, breaking changes to a documented surface
come only in a major version.
