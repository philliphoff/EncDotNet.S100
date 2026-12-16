---
name: s131-marine-harbour
description: |
  IHO S-131 Marine Harbour Infrastructure (FC and PC Edition 2.0.0,
  GML, application namespace `http://www.iho.int/S131/2.0`, 1.0 also
  read): berths, bollards, mooring buoys, dolphins, locks, dry docks,
  terminals, harbour basins, authorities, and **Lua portrayal**
  (S-100 Part 9A) through a GML-to-Lua host bridge — the only GML
  product whose bundled catalogue is Lua. Load `s100-gml-products` with it.
  USE FOR: `src/EncDotNet.S100.Datasets.S131/**`,
  `tests/EncDotNet.S100.Datasets.S131.Tests/**`, `S131DatasetProcessor`,
  `content/S131/**`, `tests/datasets/S131/**`; the S-131 use of Core's `PortrayalLuaDataProvider`, harbour infrastructure features.
  DO NOT USE FOR: S-101 ENC / ISO 8211 (s101-enc), the Lua engines and
  `LuaRuleExecutor` themselves (s100-framework), S-127
  (s127-marine-services), rules shared by all GML products
  (s100-gml-products).
---

# S-131 Marine Harbour Infrastructure

Load `s100-gml-products` too; this skill records only S-131 specifics.

## Code map
- `src/EncDotNet.S100.Datasets.S131/` — `S131DatasetReader`,
  `S131Dataset`, typed `DataModel/S131HarbourInfrastructureDataset`,
  `Validation/S131HarbourInfrastructureRules`. No catalogue or executor
  class: the processor opens the plain `VectorPortrayalCatalogue`.
- Processor: `src/EncDotNet.S100.Datasets.Pipelines/S131DatasetProcessor.cs`
  — a thin `VectorDatasetProcessor<S131Feature>` like every GML product
  (layer key `s131.main`, information types, validation). The engine
  comes from the catalogue: the bundled PC is Lua, but an XSLT catalogue
  draws through the same processor.
- Catalogue: `content/S131/{fc,pc}/` from
  `iho-ohi/S-131-Product-Specification-Development` @ `1a6ff0c`
  (tag `ed2.0.0`, final FC 2026-09-01; upstream defects listed there); provenance in `content/S131/README.md`. Palettes
  Day/Dusk/Night.
- Fixtures: `tests/datasets/S131/harbour_*.gml`.

## GML + Lua bridge
1. `S131DatasetReader` parses GML into `S131Dataset`.
2. `VectorDatasetProcessor` builds one `GmlPortrayalDataView` (Core
   `Pipelines/Vector/Portrayal`) over the dataset, with the
   `FeatureCatalogue` resolving association codes, and runs Core's
   generic `PortrayalLuaDataProvider` over it (the Part 13 host
   functions: `HostGetFeatureIDs`, `HostFeatureGetCode`,
   `HostFeatureGetSimpleAttribute`, …). The `FeatureCatalogue` is also
   the `ITypeInformationResolver` behind the type-info functions. There
   is no S-131-specific provider; fix host behaviour in Core.
3. It runs the shared `LuaRuleExecutor` (Core `Pipelines/Vector/Lua`)
   with a `PortrayalLuaDataProviderFactory` and the shared
   `LuaContextParameterBindings`, from the entry rule
   `PortrayalEngineSelector` picks (`main`). No anchor provider, no
   post-parse transform.
4. Output goes through the shared `DrawingInstructionParser`
   (`src/EncDotNet.S100.Core/Pipelines/Vector/`); extend it rather than
   forking if S-131 emits new instruction forms.

## Product rules
- **One `<S131:members>` container** holds features *and* information
  types (no `<member>`/`<imember>` split; root `<imember>` is still
  read for forward compatibility). Info types are told apart by the
  reader's closed `InformationTypeCodes` set from the FC.
- Lua IDs are the view's dense handles plus one: features first, then
  information types. `HostPortrayalEmit` maps them back to `gml:id`.
- Geometry is inline; `GmlPortrayalDataView` exposes it as spatial
  records (one per geometry, surfaces with ring curves) in the shape
  `HostGetSpatialData` returns. Core's `PortrayalLuaShims` supply the
  Lua `HostGetSpatial`, `SpatialAssociation` and `HostSpatialRelate`
  wrappers.
- Lua rules navigate complex attributes with `"complexCode:index"`
  paths; the view resolves these against `S100AttributeSet`.
- The PC declares `TwoShades` where S-101 declares `FourShades`; the
  shared `LuaContextParameterBindings` table binds it as the inverse.
- Rules must run on both Lua engines (Lua-CSharp default, MoonSharp
  selectable; both Lua 5.2). `PortrayalLuaShims.ContainsGuard` patches
  a MoonSharp nil/void quirk in `contains`.
- Upstream Lua is byte-identical; adaptations go in the dataset
  library (as S-411 keeps its `Adapter/` in its project), not in
  `content/S131/`.
