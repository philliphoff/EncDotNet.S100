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
  `PortrayalProfiles.S123` (one catalogue workaround); no product-specific
  portrayal code.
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
  `S123-R-4.6` (permitted primitives), `S123-R-4.6-RING`,
  `S123-R-7.7` (unique ids),
  `S123-R-7.8` (DataCoverage), `S123-R-FC-ROLE`, `S123-R-FC-NAVTEX`,
  `S123-R-FC-MMSI`, `S123-GML-GEOM-REF`; ranges and references are the
  generic `S158-100-100_0183`, `_0172` and `_0178`.
- Portrayal: the bundled Lua PC runs on the generic
  `PortrayalLuaDataProvider` over `GmlPortrayalDataView`.
  `RadioStation` emits `RDOSTA02`/`TOWERS15` and sector legs via
  `AugmentedRay`; areas emit dashed `CHBRN` lines and a name label;
  DataCoverage/Quality emit `NullInstruction`. Fix host gaps in Core.
- Viewing groups: every feature rule draws in 31020, labels add text
  groups 11 and 32, `Default.lua` uses 21010 and `S100Scripting.lua` adds
  90020/90021/90022. The upstream PC declares only 11 and 38010 and its one
  layer (id `1`, listed by DisplayBase, StandardDisplay and
  OtherInformation) holds only 38010. Categories map to groups through the
  catalogue's mode → layer → group membership (`DisplayModeMembership`,
  Part 9 §9-13.3.16/18), never by group number, and an instruction hides
  when any of its groups does (Part 9 §9-11.1.3), so upstream S-123 draws
  only under **All**. `S123PortrayalWorkarounds.ViewingGroupLayer`
  (`s123.viewing-group-layer`, H1 overlay of `portrayal_catalogue.xml`,
  `PortrayalProfiles.S123`) adds the unshown groups to layer 1, so S-123
  draws identically in every category. Upstream:
  iho-ohi/S-123-Product-Specification-Development#45. Its defect check
  (`PortrayalDefectChecks.ViewingGroupsOutsideDisplayModes`) scans the Lua
  rules statically (`ViewingGroupCoverage.ScanLua`); a new group computed
  at run time would be missed.
  UI that lists groups or modes (Display controls, Text toolbar, Chart
  reference) reads `PortrayalCatalogueManager.GetEffectiveCatalogue`, never
  `GetProvider(spec).Catalogue`, so it sees the overlaid groups (#2117).
- MCP `identify_features`/`describe_feature` `sections` come from pick
  contributors, not processor `BuildPickSections`, so they don't carry the
  radio card; the viewer's Object Information does.
- Default S-98 plane: `OtherChartOverlays`.
