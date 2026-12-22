---
name: s127-marine-services
description: |
  S-127 Marine Traffic Management / Marine Resources and Services
  (Edition 2.0.0, GML) specifics for this repo: namespaces, the
  reader, information types and their associations, and the bundled
  Lua portrayal catalogue (S-100 Part 9a) drawn through the generic host. USE FOR: changes under
  src/EncDotNet.S100.Datasets.S127/, tests/EncDotNet.S100.Datasets.S127.Tests/,
  src/EncDotNet.S100.Specifications/content/S127/, S127DatasetProcessor;
  pilot boarding places, routeing measures, VTS areas, signal stations,
  restricted/military/caution areas in S-127 data. Load
  s100-gml-products too. DO NOT USE FOR: S-122 protected areas
  (s122-marine-protected-areas), S-124 (s124-nav-warnings), S-129 UKC
  (s129-ukc), S-101 ENC (s101-enc).
---

# S-127 Marine Traffic Management

Load `s100-gml-products` too; this skill records only S-127 specifics.

## Code map
- Reader/model: `src/EncDotNet.S100.Datasets.S127/`
  (`S127DatasetReader`, `S127Dataset`, typed model
  `DataModel/S127MarineServicesDataset` with `S127Authority` (an
  information type), `S127OtherFeature`, …; no catalogue or Lua class —
  the processor opens the plain `VectorPortrayalCatalogue`).
- Processor: `src/EncDotNet.S100.Datasets.Pipelines/S127DatasetProcessor.cs`
  — a thin `VectorDatasetProcessor<S127Feature>`, information types
  included.
- Bundled FC 2.0.0 (2026-09-01) / Lua PC 2.0.0:
  `src/EncDotNet.S100.Specifications/content/S127/2.0.0/{fc,pc}` from
  `iho-ohi/S-127-Product-Specification-Development` @ `18fa060` (tag
  `ed2.0.0`); provenance and quirks in `content/S127/README.md`.
- Fixtures: `tests/datasets/S127/` — all synthetic; no upstream sample
  data is published. `marine_relationships.gml` has `imember`
  information types (Authority, ContactDetails, ServiceHours,
  NauticalInformation) and feature → information / feature associations.
- Host tests: `tests/EncDotNet.S100.Datasets.S127.Tests/S127LuaHostTests.cs`.

## Spec anchors
- Canonical: **S-127 Edition 2.0.0**; upstream
  iho-ohi/S-127-Product-Specification-Development.
- App namespace `http://www.iho.int/S127/2.0`; root `<S127:Dataset>`.
- s100gml: the reader accepts `http://www.iho.int/s100gml/5.0`
  (canonical) and `http://www.iho.int/S100/profile/s100gml/1.0`
  (legacy, as in S-124 Ed 1.0.0). When copying S-124 code, check the
  namespace constants.

## S-127 quirks
1. Features are namespace-driven: any object in a `member` / `imember`
   / `members` / `imembers` wrapper not in the GML or s100gml namespace
   is taken (`IsApplicationSchema`). Information types are those whose
   code is in the reader's closed `InformationTypeCodes` set (FC 2.0.0:
   `Authority`, `ContactDetails`, `Applicability`, `Regulations`,
   `Restrictions`, `Recommendations`, `NauticalInformation`,
   `ServiceHours`, `NonStandardWorkingDay`, `ShipReport`,
   `SpatialQuality`, plus the abstract `InformationType`,
   `AbstractRxN`), whatever the wrapper. Keep that set in step with the
   FC.
2. **Authority is an information type** in FC 2.0.0. Supervised areas
   (`RestrictedArea`, `MilitaryPracticeArea`, `WaterwayArea` and the
   `ReportableServiceArea` subtypes: VTS, PilotService,
   ShipReportingService, …) reference it through `ServiceControl` /
   `controlAuthority`. `PilotBoardingPlace` has no `controlAuthority`
   (it is an `OrganizationContactArea`: `theContactDetails`). The typed
   model also reads the pre-release `theAuthority` role and
   `authorityName` attribute.
3. Feature codes from pre-release drafts that aren't in FC 2.0.0
   (`ShipReportingServiceArea`, `RestrictedAreaNavigational`) draw with
   the `Default` rule (`QUESMRK1`).

## Portrayal
- `content/S127/2.0.0/pc/` is upstream, byte-identical Lua: `main.lua`
  plus one rule per feature type and the S-100 framework scripts
  (`S100Scripting`, `PortrayalModel`, `PortrayalAPI`). Day, Dusk and
  Night palettes ship.
- No product code: `PortrayalEngineSelector` picks Lua from the rule
  files, and Core's `PortrayalLuaDataProvider` over a
  `GmlPortrayalDataView` (FC as `IAssociationBindingResolver`, bindings
  inherited from supertypes) answers the host calls. Lua ids: features
  first, then information types. Fix host gaps in Core, workarounds
  only through the registry (#2087).
- What the rules read: feature attributes (`featureName` with
  `nameUsage` — no `nameUsage` 1/2 means no name is placed),
  `GetFeatureAssociations('TextAssociation')` and
  `('StructureEquipment', 'theEquipment')` when placing a name. No S-127
  rule calls `ProcessNauticalInformation`, so information associations
  don't change the drawing today; the host still answers them
  (`S127LuaHostTests`).
- Upstream names: `portrayal_catalogue.xml` lists
  `ISPSCodeSecurityLevel.lua` for `Rules/IspsCodeSecurityLevel.lua`.
  `EmbeddedAssetSource`'s case-insensitive fallback and the
  case-insensitive Lua `require()` loader make it load on
  case-sensitive file systems — don't rename the upstream file.
- Rules handle only some geometries (e.g. `PilotService` surfaces only,
  `TextPlacement` is empty); others fall back to `Default`.
