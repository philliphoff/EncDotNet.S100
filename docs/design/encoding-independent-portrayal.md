# Encoding-independent portrayal

> Status: **Proposed.** No production code yet. This note is the contract the
> migration phases in [§8](#8-migration-plan) implement against. Claims that
> could not be checked against the specification are marked **TBD**.

A vector product should render with any portrayal catalogue (PC) that is
registered for it, whether that catalogue's rules are XSLT (S-100 Part 9) or
Lua (S-100 Part 9a), without code changes. Where an upstream catalogue has a
known defect, we apply a named, tested workaround through a defined hook, and
the catalogue files stay byte-identical. The reading and rendering pipeline
must not get slower.

## 1. Problem

The final Edition 2.0.0 portrayal catalogues of S-122 and S-127, adopted with
S-123 and S-131 in IHO Phase 2 (in force 10 October 2026), moved from XSLT to
Lua. The pre-release 2.0.0 catalogues we bundle are XSLT. The GML encoding and
the feature catalogues did not change in any way that matters to portrayal.
Only the rule language did.

S-100 keeps encoding and portrayal language independent:

- A rule file declares its language in `fileFormat` (`xslt` or `lua`, S-100
  Part 9 §9-13.3.29 and §9-13.3.31). The catalogue, not the data, decides the
  engine.
- XSLT rules read the Part 9 data input schema ("FeatureXML", Part 9 §9-7).
- Lua rules have no input schema. They pull features, information types,
  attributes, associations and spatial objects through the Part 13 host
  functions (Part 9a §9a-7 to §9a-10; Part 13 §13-7.5 and §13-8.2.1).

Both inputs describe the Part 3 General Feature Model, not an encoding. Our
code couples the three things anyway:

| Product | Encoding | Engine today | How the engine is chosen | Engine input |
|---|---|---|---|---|
| S-101, S-401 | ISO 8211 | Lua | Hard-coded `S101LuaRuleExecutor` in `S101DatasetProcessor` | `S101LuaDataProvider` (1,291 lines) over ISO 8211 records |
| S-57 | ISO 8211, translated to S-101 | Lua | Hard-coded in `S57DatasetProcessor` | `S101LuaDataProvider` over the translated dataset |
| S-131 | GML | Lua | Hard-coded in the standalone `S131DatasetProcessor` | `S131LuaDataProvider` (882 lines) over `S131Dataset` |
| S-125 AtoN symbols | GML portrayed with the S-101 PC | Lua | Hard-coded supplemental pass in `S125DatasetProcessor` | `S125AtonLuaDataProvider` (577 lines) over a projection to S-101 types |
| S-122, S-124, S-125 status, S-127, S-128, S-129, S-201, S-412, S-421 | GML | XSLT | `GmlDatasetProcessorBase` never passes a Lua executor; `GmlPortrayalCatalogueBase.BuildRules` marks every top-level rule `Xslt` | `GmlFeatureXmlSource<T>` or a subclass |
| S-411 | GML | XSLT | Same as above | `S411FeatureXmlSource` passes the original GML through |
| AML | ISO 8211 (S-57) | Hand-written C# | Code-defined (`PortrayalBasis.Application`) | Out of scope |

The consequences:

1. **A new catalogue edition in the other language needs code.** Bundling the
   final S-122 PC today would produce nothing. `GmlPortrayalCatalogueBase`
   returns no Lua sources, and `VectorPipeline` always runs XSLT and runs Lua
   only when a processor injects a product-specific executor.
2. **Each Lua product carries its own provider.** The three providers each
   register the same 27 `Host*` functions (S-101 adds `HostSpatialRelateCore`). S-131 has private copies of
   the S-101 Lua shims (`SpatialAssociationShim`, `HostGetSpatialShim`,
   `ContainsGuard`). Each new Lua product would add a fourth.
3. **`RuleFile.FileFormat` is parsed but not used to choose the engine.**
   Rule types come from the file extension (S-101, S-131) or are hard-coded
   (`GmlPortrayalCatalogueBase`, S-411).
4. **Only S-101 is versioned.** `CatalogueEditions` picks an S-101 edition by
   policy. Every other processor calls `GetProvider("S-xxx")` on the
   unversioned slot, so the Edition chooser and custom catalogues only half
   apply to them.
5. **Workarounds are scattered across eight extension mechanisms**
   ([§6.1](#61-existing-workarounds-mapped-to-hooks)), and none of them records
   which catalogue edition it was written for.

## 2. Goals and non-goals

Goals:

- **G1 — Drop-in catalogues.** Registering a portrayal catalogue for a vector
  product, whether bundled, chosen in the Edition chooser, or supplied as a
  custom catalogue, renders that product with no code change, whichever rule
  language the catalogue uses.
- **G2 — Named hooks for known issues.** Every deviation from plain
  specification behaviour is a named workaround. It is attached at a defined
  hook, scoped to the catalogue editions it was written for, linked to its
  upstream issue, and covered by a test. A catalogue no workaround matches
  runs as the specification says.
- **G3 — One adapter per engine.** One FeatureXML writer and one Lua data
  provider, each written once over an encoding-neutral data view.
- **G4 — No performance regression.** Cold load, render and pan/zoom stay
  within run-to-run noise of the baseline ([§7](#7-performance)).

Non-goals:

- Gridded products (S-102, S-104, S-111). They use the coverage pipeline. The
  S-102 Lua catalogue is a candidate for later work ([§10](#10-open-questions)).
- AML. Its portrayal is code-defined and it has no S-100 catalogue.
- Interoperability catalogues (Part 16) and S-98 rules. They act on drawing
  instructions after this pipeline and don't change.
- Editing or validating catalogues beyond what loading them needs.

## 3. Constraints

- **Upstream catalogues stay byte-identical.** This is a repository rule.
  Workarounds are overlays or wrappers, never in-place edits.
- **Readers must not lose data that portrayal can ask for.** A new catalogue
  may read an attribute the old one ignored. Readers capture every attribute,
  its multiplicity and its nesting, and every association, whether or not a
  typed model exposes it.
- **S-101 topology is real.** S-101 features reference shared spatial records
  with orientation. `HostSpatialGetAssociatedFeatureIDs` walks shared edges
  (DEPARE03 finds the neighbouring depth area through it), and masking acts on
  edges. A neutral model must keep spatial objects as records. Coordinate
  lists are not enough.
- **The Part 13 host interface is identifier-based.** Lua asks for features,
  attributes and spatial objects by id and attribute path, one call at a time.
  An engine adapter that has to search for each answer is too slow for S-101.
- **Both Lua engines must keep producing identical output**
  (`LuaEngineDifferentialTests`).
- **The S-101 portrayal-instruction cache must stay valid.** Its key already
  includes the PC hash. It must also include the engine and the active
  workaround set.

## 4. Decision overview

```text
 reader (ISO 8211 | GML)                      per encoding; unchanged API for callers
        │
        ▼
 IPortrayalDataView                           encoding-neutral, read-only, handle-based
   features · information types · attributes (multiplicity, nesting)
   associations (association, role, target) · spatial objects + spatial associations
        │            ▲
        │            └── data-view decorators (workaround hook H3)
        ├───────────────────────────────┐
        ▼                               ▼
 FeatureXmlWriter                 PortrayalLuaDataProvider      one each, in Core
 (Part 9 §9-7 input)              (Part 13 host functions)
        │                               │
        ▼                               ▼
 XsltRuleExecutor                 LuaRuleExecutor               existing, unchanged
        └───────────────┬───────────────┘
                        │  chosen by PortrayalEngineSelector from RuleFile.FileFormat
                        ▼
              DrawingInstruction list
                        │  IDrawingInstructionTransform (hook H5)
                        ▼
              existing pipeline: display filters, S-98, scene, renderer
```

The catalogue selects the engine. The product registration contributes only
engine-agnostic behaviour (context-parameter bindings, display planes, legends,
pick-card extras) and its scoped workarounds.

## 5. Design

### 5.1 The data view: `IPortrayalDataView`

A read-only view over one dataset, in `EncDotNet.S100.Core`
(`Pipelines/Vector/Portrayal`). It follows the Part 13 data-access functions
(§13-8.2.1), because they are the more demanding of the two inputs. FeatureXML
can be written from the same calls.

```csharp
public interface IPortrayalDataView
{
    FeatureCatalogue FeatureCatalogue { get; }

    ReadOnlySpan<int> FeatureHandles { get; }
    ReadOnlySpan<int> InformationHandles { get; }
    string GetCode(int handle);                       // feature or information type code
    string GetExternalId(int handle);                 // gml:id or "RCNM:RCID", for pick and cache keys

    // Part 13 attribute paths: "featureName:1;" etc.
    IReadOnlyList<string?> GetSimpleAttribute(int handle, AttributePath path, string code);
    int GetComplexAttributeCount(int handle, AttributePath path, string code);
    void VisitAttributes(int handle, IAttributeVisitor visitor);      // FeatureXML and pick

    IReadOnlyList<AssociationEntry> GetAssociations(int handle);      // (kind, association, role, target)

    IReadOnlyList<SpatialAssociation> GetSpatialAssociations(int featureHandle);
    SpatialRecord GetSpatial(SpatialId id);           // point, multipoint, curve, composite curve, surface
    ReadOnlySpan<int> GetFeaturesUsingSpatial(SpatialId id);
}
```

Design rules:

- **A view, not a copy.** Implementations wrap the store the reader already
  built. Nothing is copied per render ([§7](#7-performance)).
- **Integer handles.** Dense `int` handles index arrays. They replace the
  `Dictionary<double, …>` lookups and gml:id maps in today's providers. The
  Lua adapter passes them to Lua as numbers, as the S-101 host does now.
- **Associations carry the association code as well as the role.** GML encodes
  only the role element. The GML view resolves the association from the
  feature catalogue's bindings once, at construction.
- **Spatial objects are records.** ISO 8211 views expose the real records.
  GML views create one spatial record per geometry when it is first asked for.
  Shared GML geometry through xlink is **TBD** ([§10](#10-open-questions)).

Implementations:

| View | Over | Replaces |
|---|---|---|
| `S101PortrayalDataView` | `S101Dataset` ISO 8211 records and their existing indexes | The data-access half of `S101LuaDataProvider`, and `S101FeatureXmlSource` |
| `GmlPortrayalDataView` | The shared GML object store ([§5.2](#52-reader-changes-gml)) | The data-access halves of `S131LuaDataProvider` and `S125AtonLuaDataProvider`, and `GmlFeatureXmlSource<T>` with its subclasses |

S-57 keeps translating to `S101Dataset` and uses `S101PortrayalDataView`. The
S-125 AtoN projection becomes a decorator that presents S-125 features as
S-101 types ([§6](#6-workaround-hooks)).

### 5.2 Reader changes (GML)

`IS100Feature` loses data the host interface can return. Its attributes are a
`string → string` dictionary, and its complex attributes hold flat
sub-attribute dictionaries. References differ by product (`GmlReference`,
`S127FeatureReference`, `S131Reference`), and some information types keep
none. The change:

- Replace `Attributes` and `ComplexAttributes` on `IS100Feature` and
  `IS100InformationType` with an ordered attribute tree, `S100AttributeSet`,
  that keeps repeated values and nested complex attributes. A
  dictionary-shaped convenience accessor stays for the pick card and MCP
  callers that want "first value of code X".
- Add `IReadOnlyList<GmlReference> References` to both interfaces, and remove
  `S127FeatureReference` and `S131Reference`.
- Fill both from one shared GML parsing routine in `Core/Gml`, so a GML reader
  captures every element generically and its typed model is built on top.
  This makes G1 hold when a new catalogue reads an attribute the typed model
  doesn't know.

The project has no external API consumers, so these are replacements, not
parallel APIs ([api-conventions](api-conventions.md)).

### 5.3 Engine adapters

**`PortrayalLuaDataProvider : ILuaDataProvider`** (Core). Binds the Part 13
host functions over `IPortrayalDataView` and the feature catalogue: data
access, type information, spatial access, `HostPortrayalEmit`. The standard
shims become engine scripts in Core, run for every Lua catalogue:
`SpatialAssociationShim`, `HostGetSpatialShim`, `HostSpatialRelateShim` (over
`S101SpatialRelate`, generalised to the view) and `ContainsGuard`. They
implement the host side of Part 13 and are not workarounds.

**`FeatureXmlWriter : IFeatureXmlSource`** (Core). Writes the Part 9 §9-7
input from the view with a forward-only `XmlWriter`. Today's
`GmlFeatureXmlSource` builds an `XElement` tree first. Information types and
associations are written generically, which covers what the S-125, S-128,
S-201 and S-421 subclasses add today. Feature selection (S-124 hidden
NAVWARN parts, S-412 warnings in force) moves to a view filter, so it applies
to both engines.

`XsltRuleExecutor`, `LuaRuleExecutor`, `LuaPortrayalSession` and
`LuaNoOpCallStripper` are unchanged.

### 5.4 Engine selection

One catalogue class, `VectorPortrayalCatalogue`, replaces
`GmlPortrayalCatalogueBase`, `S101PortrayalCatalogue` and
`S131PortrayalCatalogue`. It builds its rules from `RuleFile.FileFormat`,
compared case-insensitively. The catalogues write `LUA` and `XSLT`; Part 9
§9-13.3.31 lists `lua` and `xslt`. Product catalogue classes remain only where
a workaround needs them, and only as hook registrations
([§6](#6-workaround-hooks)).

`PortrayalEngineSelector` reads the catalogue's top-level rule files
(`ruleType` `TopLevelTemplate`, §9-13.3.33):

- All `lua`: Lua engine.
- All `xslt`: XSLT engine.
- Mixed: the load fails with a diagnostic naming the files. Whether Part 9
  allows a catalogue to mix languages is **TBD**. No catalogue we know of
  does.

Part 9 allows several top-level rules for an application to choose from
(§9-13.3.29), for example S-201's `main_PaperChart` and S-421's
`main_Simplified`. Choosing one is a product setting with a default, separate
from engine selection.

`VectorPipeline` stops building an `XsltRuleExecutor` on every call. It takes
the one `IVectorRuleExecutor` the selector built. S-125's supplemental pass
becomes a second pipeline run over a second catalogue (the S-101 PC) with its
own selection, not a special case.

### 5.5 Catalogue resolution

Every vector processor resolves its catalogue through `CatalogueEditions.Select`
(policy, pin, custom override), as S-101 does today. Bundled content moves to
versioned folders (`content/<SXXX>/<edition>/fc|pc`) for every product, so a
new edition is added next to the old one. A custom catalogue, set in the viewer
or passed to `S100PipelineHost`, is then an ordinary selection result that
gets the same engine selection and the same workaround matching.

The feature catalogue is selected with the portrayal catalogue. The Lua
type-information functions answer from it, and the GML view resolves
associations from it.

### 5.6 Product portrayal profile

Behaviour that depends on the product, not on the engine, moves into a
`PortrayalProfile` on the `ProductRegistration` in `S100Products`:

- **Context-parameter bindings.** One shared table, keyed by parameter id,
  maps `MarinerSettings` to every parameter a catalogue may declare
  (`SafetyContour`, `SafetyDepth`, `ShallowContour`, `DeepContour`,
  `FourShades`, `TwoShades`, `NationalLanguage`, `PreferredLanguage`,
  `SafetyHeight`, …). `LuaRuleExecutor` already binds only the parameters a
  catalogue declares, so a new edition that declares a known parameter needs
  no code. Unknown declared parameters take their catalogue default and are
  logged once.
- **Default top-level rule**, display planes, legend, pick-card extras,
  navigational-warning info, suppression and time filtering. These are today's
  `GmlDatasetProcessorBase` virtuals, kept as they are.

`GmlDatasetProcessorBase` and `S131DatasetProcessor` merge into one
engine-agnostic `VectorDatasetProcessor`. S-101 and S-57 keep their processors
for ISO 8211-specific features (updates, water-level shift, alerts, depth
re-portrayal) but get their executor from the selector.

## 6. Workaround hooks

A workaround is a `PortrayalWorkaround` registered on the product
registration:

```csharp
public sealed record PortrayalWorkaround(
    string Id,                                // "s401.waterway-profile-entry-point"
    string Reason,                            // one line, shown in diagnostics
    Uri? UpstreamIssue,
    CatalogueMatch AppliesTo,                 // product, edition range, engine
    PortrayalHook Hook);                      // one of H1–H5
```

The hooks, in pipeline order:

| Hook | Acts on | Contract |
|---|---|---|
| **H1 Catalogue overlay** | The catalogue's asset source | Adds or replaces files by name in a layer above the upstream source. Upstream bytes are untouched. |
| **H2 Engine prelude** | The engine after the catalogue loads | Lua: scripts run after the standard shims and before context parameters. XSLT: extension objects and parameters. |
| **H3 Data-view decorator** | `IPortrayalDataView` | Wraps the view to rename, translate or project data. |
| **H4 Context-parameter override** | One declared parameter | Replaces the shared binding for this product. |
| **H5 Instruction transform** | `DrawingInstruction` list | The existing `IDrawingInstructionTransform`. |

Rules:

- **Matched once per catalogue load,** not per feature. The active set is
  recorded with the catalogue and added to the instruction-cache key.
- **Scoped and self-checking.** `CatalogueMatch` names the editions the
  workaround was written for. H1 and H2 workarounds also check that their
  target exists: the file they replace, or the Lua function they patch. A
  workaround whose target is missing is skipped with a warning.
- **Visible.** Applied and skipped workarounds are logged and listed in the
  dataset inspector and the MCP dataset info. A chart drawn with workarounds
  says so.
- **Tested.** Each workaround has a test that fails if it stops applying to
  the edition it targets, in the style of `S401PortrayalPatchTests`.

Generic loading behaviour is not a workaround and becomes the default for every
catalogue: case-insensitive resolution of XSLT includes (needed by S-127's
pre-release catalogue) and the fetch-rule fallback resolver (S-125, S-201,
S-411, S-421).

### 6.1 Existing workarounds mapped to hooks

| Today | Product | Hook |
|---|---|---|
| `Adapter/main.xsl` replaces `mainRule` (empty upstream templates, wrong ice namespace, display-list dialect) | S-411 | H1, plus the S-411 pass-through FeatureXML as a product setting (**TBD** whether the view can replace it) |
| `Adapter/outlineOnly.xsl` substituted for `main` (stacked 70% fills, upstream #51) | S-128 | H1 |
| `WaveHeightRulePatch` serves `WaveHeightWarning.xsl` under the manifest name (upstream 1e4fe55) | S-412 | H1 |
| `S129XmlResolver` for sub-directory template references | S-129 | Generic default, if it holds for other catalogues; otherwise H1 |
| `FeatureNamePatch` (optional `nameUsage`), `SpanClearanceGuard` (PC 2.1.0 missing `verticalClearance`) | S-101 | H2 |
| `S401PortrayalPatches` (IEHG #40, #41) | S-401 | H2 |
| `S201` listed-value label → code in `TransformAttributeValue` | S-201 | H3 |
| `S101LegacyFeatureNames` | S-101 | H3 |
| `S125AtonPortrayalProjection` (S-125 aids as S-101 types) | S-125 | H3, applied to the supplemental S-101 pass |
| `TwoShades = !FourShades` | S-131 | Shared table ([§5.6](#56-product-portrayal-profile)) |
| `S101SafconTransform`, `SafetyContourHalo` | S-101 | H5 |
| S-129 fallback area fill in `PostProcessInstructions` | S-129 | H5 |

`S101VerticalShift` and `S101DepthAdjustmentPortrayal` are features
(water-level adjustment), not workarounds. They stay with the S-101 processor
and act through H3 and a portrayal session.

## 7. Performance

The S-101 Lua pass dominates cold load (about 1 s a cell, per
`IPortrayalInstructionCache`). The design keeps that path as fast as it is now
or faster:

- **No copy.** `S101PortrayalDataView` is today's provider lookups moved
  behind an interface, over the same records and indexes. The GML view wraps
  the parsed store. Neither builds a second model per render.
- **Cheaper calls.** Integer handles and arrays replace boxed `double` keys and
  string id maps. Attribute paths are parsed once and cached. Spatial records
  for GML are built when first asked for.
- **Interface dispatch is noise next to the Lua boundary.** If profiling shows
  otherwise on S-101, `PortrayalLuaDataProvider<TView>` with a struct-constrained
  generic removes the virtual calls without a second implementation.
- **Streaming FeatureXML.** `XmlWriter` instead of building an `XElement`
  tree should reduce allocation on the XSLT path.
- **Setup once per catalogue.** Engine selection, workaround matching, XSLT
  compilation and Lua source loading happen at catalogue load and are cached as
  today. `LuaNoOpCallStripper` and portrayal sessions are unchanged.
- **Caches stay correct.** The instruction-cache key adds the engine and the
  workaround set to the existing FC and PC hashes.

Gates:

- Before phase 1, record a PerfRunner `baseline` and measure run-to-run noise.
- Every phase compares against it with PerfReport. A phase that regresses cold
  load, render or `viewer-stress` settle times beyond the measured noise does
  not merge.
- S-101 moves last ([§8](#8-migration-plan)), so the generic provider is
  proven and profiled on GML products first.

## 8. Migration plan

Each phase merges on its own and keeps every product rendering.

| Phase | Work | Done when |
|---|---|---|
| **P0 Safety net** | Drawing-instruction golden snapshots for every vector product and catalogue we bundle; PerfRunner baseline and noise measurement. | Snapshots and baseline committed. |
| **P1 Data view** | `IPortrayalDataView`; the GML reader changes in §5.2; `GmlPortrayalDataView`; `S101PortrayalDataView` extracted from the provider. | Unit tests for attribute multiplicity, nesting and associations on every GML product's fixtures. Snapshots unchanged. |
| **P2 Lua adapter** | `PortrayalLuaDataProvider` and the shared shims; move S-131, then S-125 AtoN, then S-101/S-401/S-57 onto it. Delete the three product providers. | Snapshots unchanged, `LuaEngineDifferentialTests` extended to S-131 and S-125, perf gate passes. |
| **P3 Engine selection** | `VectorPortrayalCatalogue`, `PortrayalEngineSelector`, `VectorPipeline` without hard-coded XSLT, `VectorDatasetProcessor`, versioned bundles and `CatalogueEditions.Select` for every product. | Swap test below passes. **Then** bundle the final S-122 and S-127 2.0.0 catalogues with no product code change. |
| **P4 XSLT adapter and hooks** | `FeatureXmlWriter`; delete `GmlFeatureXmlSource` subclasses and `S101FeatureXmlSource`; `PortrayalWorkaround` registry; move every row of §6.1. | Snapshots unchanged; each workaround has its test; diagnostics list them. |
| **P5 New products** | S-123 reader on the shared GML store; S-131 final 2.0.0 catalogue refresh. | S-123 renders with its upstream Lua catalogue through registration only. |

**Swap test (G1).** A test fixture ships two minimal portrayal catalogues, one
XSLT and one Lua, each drawing every feature's geometry with a fixed style.
For every registered vector product, the test renders the product's fixture
with each catalogue and checks that each feature produces at least one
instruction. This proves the engine choice is independent of the product and
its encoding, and it runs in CI without licensed data.

## 9. Alternatives considered

- **Port S-122 and S-127 the way S-131 was done.** This is the least work now.
  It adds a fourth and fifth Lua provider and repeats the work at the next
  language change. It doesn't meet G1.
- **Choose the engine by encoding** (GML → XSLT, ISO 8211 → Lua). S-131 and
  the Phase 2 catalogues already break this, and the specification doesn't
  link the two.
- **Copy every dataset into a neutral model.** This is simpler to write, but
  it doubles memory and adds a full pass on every S-101 cell load. It fails G4.
- **Use FeatureXML as the neutral model and answer Lua host calls from it.**
  An XML lookup per host call is too slow, and FeatureXML has no spatial
  topology for S-101.
- **Translate one rule language into the other.** This breaks the
  byte-identical rule, and the result can't be maintained against upstream
  changes.
- **Patch upstream catalogue files in place.** The repository forbids it, and
  in-place patches can't be scoped to an edition or listed in diagnostics.

## 10. Open questions

1. Does Part 9 allow one catalogue to mix XSLT and Lua rule files? Until
   answered, mixed catalogues fail to load (§5.4).
2. Do GML datasets share geometry between features through xlink often enough
   to need real spatial records in the GML view? If so, `GetFeaturesUsingSpatial`
   should return every sharing feature, not just the owner.
3. Default when a workaround's edition range doesn't cover a newer catalogue
   but its self-check passes: apply with a warning, or skip? This note proposes
   **skip and warn**, so a new edition renders as published until someone
   confirms the workaround still applies.
4. Can S-411's pass-through FeatureXML be replaced by the view plus an H1
   overlay, or does the adapter depend on the original GML shape?
5. Should the S-102 Lua catalogue move to the same selection later? It
   produces coverage styling, not vector instructions, so it would need a
   coverage counterpart of the engine adapters.

## 11. Documentation and skill changes

When the phases land:

- `s100-framework` skill: replace "keep these paths separate" (Lua, XSLT and
  coverage catalogues) with the engine-selection model in this note.
- `s122-marine-protected-areas`, `s127-marine-services` and
  `s131-marine-harbour` skills, and each affected `src/*/README.md`: describe
  the Lua catalogues and the workarounds that apply.
- [Map rendering architecture](map-render-architecture.md) and
  [Rendering-backend contract](rendering-backend-contract.md): link here for
  the stages above `VectorPortrayalResult`.
