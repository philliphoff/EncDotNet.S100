---
name: s123-marine-radio-services
description: |
  IHO S-123 Marine Radio Services (Edition 2.0.0, GML, application
  namespace `http://www.iho.int/S123/2.0`): radio stations, NAVAREA /
  METAREA / NAVTEX / GMDSS / SAR / radio service areas, and the
  information types that carry frequencies, broadcast times, service
  hours and contacts; productIdentifier-first detection against the
  S-122 sample; the typed model, radio information gathering and the
  radio pick card; Lua portrayal through the generic GML Lua host.
  Load `s100-gml-products` with it.
  USE FOR: `src/EncDotNet.S100.Datasets.S123/**`,
  `tests/EncDotNet.S100.Datasets.S123.Tests/**`, `S123DatasetProcessor`,
  `S123RadioServiceInfo`, `RadioServiceSection`, `content/S123/**`,
  `tests/datasets/S123/**`; the S-123 product registration.
  DO NOT USE FOR: S-122 protected areas, even though its official sample
  uses the old S-123 namespace (s122-marine-protected-areas); the Lua
  engines and `LuaRuleExecutor` (s100-framework); rules shared by all GML
  products (s100-gml-products).
---

# S-123 Marine Radio Services

Load `s100-gml-products` too; this skill records only S-123 specifics.

## Code map
- `src/EncDotNet.S100.Datasets.S123/` — `S123DatasetReader` (internal),
  `S123Dataset`, `S123FeatureTypes` / `S123InformationTypes`
  (`S123TypeCodes.cs`), typed `DataModel/S123RadioServicesDataset`,
  `DataModel/S123RadioInformation`, `Validation/S123RadioServicesRules`.
- Processor: `src/EncDotNet.S100.Datasets.Pipelines/S123DatasetProcessor.cs`
  — a thin `VectorDatasetProcessor<S123Feature>` with
  `PortrayalProfile.Default`; no product-specific portrayal code.
  `BuildPickSections` adds a `RadioServiceSection` built by
  `S123RadioServiceInfo` (internal).
- `RadioServiceSection` / `RadioServiceInfo` live in Core
  (`DatasetPipelines/RadioServiceInfo.cs`) so any product can raise the
  radio card; the viewer shows it with `RadioServiceCardViewModel`
  (`PickReport.Section.Radio`).
- Catalogue: `content/S123/2.0.0/{fc,pc}/` from
  `iho-ohi/S-123-Product-Specification-Development` @ `5e0ad7a`
  (tag `ed2.0.0`, FC 2026-09-01). Provenance and upstream defects in
  `content/S123/README.md`. Palettes Day/Dusk/Night.
- Fixtures: `tests/datasets/S123/radio_services.gml` (every feature and
  information type), `radio_invalid.gml` (one breach per rule),
  `radio_member_wrappers.gml` (`<member>`/`<imember>`). All synthetic;
  never commit the upstream `GML/` samples.

## Detection
- The official S-122 sample's root is `S123:DataSet` in
  `http://www.iho.int/S123/gml/1.0` with productIdentifier
  `INT.IHO.S-122.1.0.0`. So `S100Products.S123` decides on
  `GmlRootInfo.DeclaredProductIdentifier` when the document declares one
  (`DeclaresProductIdentifier("S-123")` matches `S-123`, `S123` and
  `INT.IHO.S-123.…`), and falls back to the S-123 namespace only when it
  declares none. Keep the two matchers mutually exclusive;
  `S123DetectionTests` and `DatasetPipelineFactoryGmlDetectionTests`
  cover both samples.

## Product rules
- **One `<S123:members>` container** holds features and information
  types; `<member>`/`<imember>` wrappers are read too. Information types
  are told apart by `S123InformationTypes.IsInformationType` (the FC's
  closed set plus the abstract `InformationType` and `AbstractRxN`).
- Feature types (FC 2.0.0): RadioStation (point), RadioServiceArea,
  ConnectivitySubscriptionArea (surface or point), GMDSSArea, NAVAREA,
  METAREA, NAVTEXServiceArea, SearchAndRescueRegion,
  WeatherForecastAndWarningArea, IndeterminateZone,
  RadioServiceAreaAggregate (no geometry), DataCoverage,
  QualityOfNonBathymetricData.
- Radio information hangs off information associations:
  `theTransmissionDetails` → TransmissionDetails (`radioChannelDetails`
  with channels and `frequencyPair`), `theBroadcastDetails` /
  TransmissionDetails ↔ BroadcastDetails (`transmissionTime`),
  `theServiceHours` → ServiceHours (`scheduleByDayOfWeek`),
  `theContactDetails`, `theControlCentre` → RadioControlCentre,
  `serviceProvider` / `coordinatingAuthority` → Authority, `theTMAS` →
  TelemedicalAssistanceService.
  `S123RadioInformation.For` walks information associations breadth-first
  up to `MaxDepth` (3), never feature associations; a contact reached
  through an Authority or RadioControlCentre records it as `Owner`.
- Frequencies are integers in hertz (`shoreStationTransmits`/`Receives`);
  `RadioFrequencyInfo.FrequencyText` shows kHz below 30 MHz, MHz above.
- Validation rule ids: `S123-R-7.5` (mandatory attributes, PS §7.5),
  `S123-R-4.6` (permitted primitives), `S123-R-4.6-RING`, `S123-R-4.5`
  (WGS 84 range), `S123-R-7.7` / `-REF` (ids and references),
  `S123-R-7.8` (DataCoverage), `S123-R-FC-ROLE`, `S123-R-FC-NAVTEX`,
  `S123-R-FC-MMSI`, `S123-GML-GEOM-REF`.
- Portrayal: the bundled Lua PC runs on the generic
  `PortrayalLuaDataProvider` over `GmlPortrayalDataView`.
  `RadioStation` emits `RDOSTA02`/`TOWERS15` and sector legs via
  `AugmentedRay`; areas emit dashed `CHBRN` lines and a name label;
  DataCoverage/Quality emit `NullInstruction`. Fix host gaps in Core.
- Every S-123 feature rule draws in viewing group 31020 (labels 32 and
  11), which the PC doesn't declare; by id it falls in Other, so the
  **Standard** display category shows nothing. Use Other or All
  (`set_display_category` `All` over MCP) to see S-123 in the viewer.
- MCP `identify_features`/`describe_feature` `sections` come from pick
  contributors, not processor `BuildPickSections`, so they don't carry the
  radio card; the viewer's Object Information does.
- Default S-98 plane: `OtherChartOverlays`.
