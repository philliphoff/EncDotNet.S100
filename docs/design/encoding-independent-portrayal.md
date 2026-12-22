# Encoding-independent portrayal

> Status: **In progress.** P0 (safety net), P1 (data view), P2 (Lua adapter)
> and the engine selection of P3 (`VectorPortrayalCatalogue`,
> `PortrayalEngineSelector`, `VectorDatasetProcessor`, `PortrayalProfile` and
> the swap test) have landed, and so has the `FeatureXmlWriter` half of P4
> (with the view filter and the S-201 data-view decorator), and so has the
> workaround registry of P4 ([§6.1](#61-existing-workarounds-mapped-to-hooks)
> records where each row landed); versioned bundles for every product and P5
> remain. This note is the contract the
> migration phases in [§8](#8-migration-plan) implement against. The first
> draft's open questions were settled on 2026-12-15; the decisions are recorded
> in the sections they affect and summarised in [§10](#10-decisions-and-follow-up).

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
6. **Every top-level rule runs.** `GmlPortrayalCatalogueBase` runs each rule
   file marked `TopLevelTemplate`. S-129's catalogue marks three helper
   templates that way besides `main.xsl`, so they run as extra passes. Part 9
   means several top-level rules to be alternatives ([§5.4](#54-engine-selection)).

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
  S-102 Lua catalogue is a candidate for later work ([§10](#10-decisions-and-follow-up)).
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
  GML views key a spatial record by geometry instance, not by feature, and
  build it when first asked for. Features that share a geometry by reference
  (Part 10b §10b-10.1.4) get the same record, so `GetFeaturesUsingSpatial`
  returns all of them. A spatial record carries its own information
  associations (Part 10b §10b-11.3), which the final S-131 rules read to find
  `SpatialQuality` through the `theQualityInformation` role. Masking
  (§10b-10.1.7) is exposed in the same form as for ISO 8211.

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
- Parse geometry into a shared store keyed by `gml:id`, and resolve geometry
  given by reference (`xlink:href` on a geometry property) against it. Inline
  geometry wins when both are given (§10b-11.3.1). Keep information
  associations and mask indicators on the geometry. Readers already resolve
  geometry references before parsing, through `GmlGeometryStore` in
  `Core/Gml` ([#2071](https://github.com/philliphoff/EncDotNet.S100/pull/2071)),
  which the IHO S-127 1.0.1 test dataset needs: its
  `ShipReportingServiceArea` surface is
  `<S100:surfaceProperty xlink:href="#TESARE.geom.0"/>`. That store, keyed
  by `gml:id`, is where the shared store starts.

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

As built ([#2086](https://github.com/philliphoff/EncDotNet.S100/issues/2086)):
the view gained `VisitAttributes`, which walks a feature's attribute tree for
the writer (Part 13 has no call that lists attributes). The filter is
`FilteredPortrayalDataView`, which renumbers handles so the view contract
holds. The writer takes a feature's primitive from its first spatial
association, so a GML feature whose only geometry is a dangling reference is
written as `NoGeometry` and gets no instructions that would have nothing to
draw. `IFeatureXmlSource.GetFeatureXml`
returns an `XPathNavigator`, and `XsltRuleExecutor` transforms it directly.
Before, the executor copied the source's reader into an `XDocument` first.
The executor also reads the display list from the transform's result
without copying it.

The writer streams to any `XmlWriter`. `GetFeatureXml` returns an
`XPathNavigator` over a compact internal store (`FeatureXmlDocument`), which
the writer fills and the XSLT engine navigates. The store keeps the nodes in
document order in fixed-size pages. Each node records only its kind, name,
value, parent and the last node of its subtree, and the navigator derives
attributes, children and siblings from that order. No text is serialised and parsed back, and there is no
`XDocument` or `XPathDocument` copy. Other approaches were measured on the
PerfRunner GML scenarios and on a synthetic 600-feature S-201 dataset:

- Serialising to UTF-8 and parsing into an `XPathDocument` cost more on
  both. The parser's fixed buffers dominate a small dataset, and new strings
  for every value dominate a large one.
- An `XDocument` loaded into an `XPathDocument` still cost more than main on
  S-124, which now carries its information types.
- Transforming the `XDocument` directly was slower on the large dataset.

The store keeps the view's own strings, and cloning a navigator allocates one
small object.

`XsltRuleExecutor`, `LuaRuleExecutor`, `LuaPortrayalSession` and
`LuaNoOpCallStripper` are otherwise unchanged.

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
- Mixed: the catalogue is invalid and fails to load with a diagnostic naming
  the files. Part 9a replaces the XSLT rules rather than adding to them ("The
  'Rules' folder XSLT contents … are replaced with Lua script files",
  §9a-13; "The XSLT processing described in Part 9 clause 9-10 is replaced
  with Lua", §9a-10), and the two input models can't be combined: XSLT gets
  one document describing every feature, Lua pulls data through host
  callbacks (Table 9a-1). None of the 20 bundled and upstream catalogues
  checked mixes them.

**One entry rule.** Part 9 says there can be more than one top-level rule
"which can be selected in an application to allow different portrayal of the
data" (§9-13.3.29). They are alternatives, not passes. Catalogues also mark
helper files as top-level: S-129 marks three helper templates, and S-411 marks
all 41 of its rule files. The selector runs exactly one entry rule, the first
of:

1. the product's configured default (`PortrayalProfile.EntryRule`), for
   example S-201 `main_PaperChart` or S-421 `main_Simplified`;
2. the top-level rule whose `id` is `main` or `mainRule`;
3. the only top-level rule.

If none applies, the catalogue fails to load with a diagnostic listing the
candidates. Lua catalogues always name `main`, whose `PortrayalMain` is the
Part 9a entry point.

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
- **Default entry rule** ([§5.4](#54-engine-selection)), display planes, legend, pick-card extras,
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
    CatalogueMatch Scope,                     // product and engine
    IReadOnlyList<string> TestedEditions,     // documentation and test targets only
    PortrayalHook Hook);                      // one of H0–H5; carries its defect check
```

The hooks, in pipeline order:

| Hook | Acts on | Contract |
|---|---|---|
| **H0 Input form** | The XSLT input | Replaces the Part 9 §9-7 FeatureXML with the dataset's source GML, for catalogues whose rules are written against the encoding. XSLT only. |
| **H1 Catalogue overlay** | The catalogue's asset source | Adds or replaces files by name in a layer above the upstream source. Upstream bytes are untouched. XSLT rule files and includes need the XSLT engine; an overlay of `portrayal_catalogue.xml` replaces the viewing groups, foundation mode, viewing-group layers and display modes (Part 9 §9-13.3.12 to §9-13.3.18) for either engine. |
| **H2 Engine prelude** | The engine after the catalogue loads | Lua: scripts run after the standard shims and before context parameters. XSLT: extension objects and parameters. |
| **H3 Data-view decorator** | `IPortrayalDataView` | Wraps the view to rename, translate or project data. |
| **H4 Context-parameter override** | One declared parameter | Replaces the shared binding for this product. |
| **H5 Instruction transform** | `DrawingInstruction` list | The existing `IDrawingInstructionTransform`. |

Rules:

- **Matched once per catalogue load,** not per feature. The active set is
  recorded with the catalogue and added to the instruction-cache key.
- **Applied while the defect is present, on any edition.** A workaround
  checks for its defect, not for a catalogue edition. If the defect is there
  it applies; if upstream fixed it, it switches itself off. A new edition gets
  exactly the workarounds whose defects it still has. `S401PortrayalPatches`
  already works this way. The check depends on the hook:
  - H1: a hash of the upstream file it replaces, or the absence of the file it
    supplies; for an overlay of `portrayal_catalogue.xml`, the content defect
    it repairs (S-123: a viewing group the rules emit is in no display mode).
  - H2: a runtime check in the script, for example
    `if WaterwayProfile == nil then`.
  - H0, H3 and H5: a condition naming the defect in the data or output, for
    example "area instruction without a fill" (S-129) or "listed value given
    as its label" (S-201, a producer defect rather than a catalogue one).
  - H4: the catalogue declares the parameter.

  `TestedEditions` records which editions the workaround was written and
  tested against. It doesn't decide whether the workaround applies.
- **Visible.** Applied and skipped workarounds are logged and listed in the
  dataset inspector and the MCP dataset info. A chart drawn with workarounds
  says so.
- **Tested.** Each workaround has a test that fails when the bundled
  catalogue no longer has the defect, in the style of
  `S401PortrayalPatchTests`. That failure is the cue to delete the
  workaround.

Generic loading behaviour is not a workaround and becomes the default for every
catalogue: case-insensitive resolution of rule files and XSLT includes (needed
by S-127, whose 2.0.0 catalogue lists `ISPSCodeSecurityLevel.lua` for
`IspsCodeSecurityLevel.lua`) and the fetch-rule fallback resolver (S-125, S-201,
S-411, S-421).

### 6.1 Existing workarounds mapped to hooks

The registry has landed. The table lists each earlier workaround, the hook this
note planned, and where it is now. Workaround ids are those of
`PortrayalWorkaround.Id`; each is registered on the product's
`PortrayalProfile.Workarounds`.

| Earlier | Product | Planned hook | Now |
|---|---|---|---|
| `Adapter/main.xsl` replaces `mainRule` (empty upstream templates, wrong ice namespace, display-list dialect) | S-411 | H1 | `s411.adapter-main-rule`, H1. Checked by the SHA-256 of the upstream `main.xsl`. |
| `S411FeatureXmlSource` passes the source GML through, because the upstream rules match `ice:IceDataSet` / `ice:seaice` rather than Part 9 §9-7 FeatureXML | S-411 | H0 | `s411.source-gml-input`, H0, through the generic `SourceDocumentFeatureXmlSource`. Checked by `xmlns:ice=` in the upstream `main.xsl`. Kept so a future upstream S-411 catalogue still drops in. |
| `Adapter/outlineOnly.xsl` substituted for `main` (stacked 70% fills, upstream #51) | S-128 | H1 | `s128.outline-only`, H1 (an overlay file served as the `main` rule's entry). Checked by an `<areaInstruction>` in the product rules. |
| `WaveHeightRulePatch` serves `WaveHeightWarning.xsl` under the manifest name (upstream 1e4fe55) | S-412 | H1 | `s412.wave-height-rule`, H1. Checked by the absence of `SignificantWaveHeightWarning.xsl`. |
| `S129XmlResolver` for sub-directory template references | S-129 | Generic default or H1 | Generic default: the catalogue's rule resolver tries the path under `Rules/`, then the bare file name, case-insensitively. |
| Helper templates marked `TopLevelTemplate` run as extra passes | S-129, S-411 | None | None: entry-rule selection ([§5.4](#54-engine-selection)). |
| `FeatureNamePatch` (optional `nameUsage`), `SpanClearanceGuard` (PC 2.1.0 missing `verticalClearance`) | S-101 | H2 | `s101.feature-name-usage` (S-101, S-401) and `s101.span-clearance-guard`, H2. Runtime checks in the scripts. |
| `S401PortrayalPatches` (IEHG #40, #41) | S-401 | H2 | `s401.waterway-profile-entry-point` and `s401.communication-area-viewing-group`, H2. |
| `S201` listed-value label → code, and IALA-A shape and colour defaults (`S201ListedValueDataView`) | S-201 | H3 | `s201.listed-value-codes`, H3. A producer defect, checked per value; no load-time check. |
| S-123 display modes leave out every viewing group the rules draw in (31020, 21010, 11, 32, 90020–90022), so only **All** draws ([#2114](https://github.com/philliphoff/EncDotNet.S100/issues/2114); upstream [iho-ohi/S-123-Product-Specification-Development#45](https://github.com/iho-ohi/S-123-Product-Specification-Development/issues/45)) | S-123 | New | `s123.viewing-group-layer`, H1: an overlay of `portrayal_catalogue.xml` adds the groups to the single layer every mode lists. Checked by `ViewingGroupsOutsideDisplayModes`, a static scan of the Lua rules (`ViewingGroupCoverage`) against the upstream modes and `Chart text` layer. |
| `S101LegacyFeatureNames` | S-101 | H3 | `s101.legacy-feature-names`, H3 (`S101LegacyFeatureNameView`), separated from the water-level view. A data defect, checked per feature. |
| `S125AtonPortrayalProjection` (S-125 aids as S-101 types) | S-125 | H3 | **Not a workaround.** The projection builds the input view of the library's own S-101 pass over the aids; it corrects no defect and has no defect to check. It stays in `S125AtonLuaRuleExecutor`. The aids pass gets `s101.feature-name-usage` (`S125PortrayalWorkarounds.AidsPass`), matched against the S-101 catalogue. |
| `TwoShades = !FourShades` | S-131 | Shared table | Shared table ([§5.6](#56-product-portrayal-profile)). |
| `S101SafconTransform` | S-101 | H5 | `s101.safcon-label-merge`, H5. A presentation choice rather than a catalogue defect, so it has no defect check; it is registered so it shows in diagnostics and the cache key. |
| `SafetyContourHalo` | S-101 | H5 | **Not migrated.** It is a feature (the halo the viewer adds to the safety contour), not a correction of the catalogue. |
| S-129 fallback area fill in `PostProcessInstructions` | S-129 | H5 | **Retired.** The bundled 2.0.0 catalogue fills every area, so the defect is absent and the fallback never fired; snapshots are unchanged without it. |

H4 has no existing row. It is covered by a synthetic workaround in
`PortrayalWorkaroundSetTests`.

H2 checks run in the scripts at runtime, as this note planned, so the S-101,
S-401 and S-57 processors match their workarounds synchronously. The
registry's `PortrayalWorkaroundRegistryTests` asserts, for every registered
workaround, either its load-time check against the bundled catalogue or a
sentinel for its runtime defect.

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
  Measured when S-101 moved ([#2088](https://github.com/philliphoff/EncDotNet.S100/issues/2088)):
  a CPU profile of `s101-host-spatial` puts the same share of time in the
  host functions before and after, and the perf gate passed on every S-101
  scenario, so the provider stays non-generic. The legacy names and water
  level are a decorator over `S101PortrayalDataView` (hook H3), and the hot
  host functions skip tier-0 JIT, as the S-101 view's lookups do.
- **One FeatureXML pass.** The writer fills the store the XSLT engine reads
  once, instead of an `XElement` tree copied into an `XDocument`, which should
  reduce allocation on the XSLT path. As built, the writer fills a compact
  navigable store directly (see §5.3).
- **Setup once per catalogue.** Engine selection, workaround matching, XSLT
  compilation and Lua source loading happen at catalogue load and are cached as
  today. `LuaNoOpCallStripper` and portrayal sessions are unchanged.
- **Caches stay correct.** The instruction-cache key adds the engine and the
  workaround set to the existing FC and PC hashes.

Gates:

- Before phase 1, record a PerfRunner `baseline` and measure run-to-run noise.
  Done in [#2076](https://github.com/philliphoff/EncDotNet.S100/issues/2076): baseline
  `99a58ee9fbd6`, the noise runs and the drawing-instruction snapshots are
  described in [Portrayal safety net](portrayal-safety-net.md).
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
| **P1 Data view** | `IPortrayalDataView`; the GML reader changes in §5.2, including the shared geometry store and geometry by reference; `GmlPortrayalDataView`; `S101PortrayalDataView` extracted from the provider. | Unit tests for attribute multiplicity, nesting, associations and shared geometry on every GML product's fixtures, including a synthetic by-reference case modelled on the S-127 sample. Snapshots unchanged except where shared geometry adds features that were missing. |
| **P2 Lua adapter** | `PortrayalLuaDataProvider` and the shared shims; move S-131, then S-125 AtoN, then S-101/S-401/S-57 onto it. Delete the three product providers. | Snapshots unchanged, `LuaEngineDifferentialTests` extended to S-131 and S-125, perf gate passes. |
| **P3 Engine selection** | `VectorPortrayalCatalogue`, `PortrayalEngineSelector` with entry-rule selection, `VectorPipeline` without hard-coded XSLT, `VectorDatasetProcessor`, versioned bundles and `CatalogueEditions.Select` for every product. | Swap test below passes. **Then** bundle the final S-122 and S-127 2.0.0 catalogues with no product code change. |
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

## 10. Decisions and follow-up

The first draft left five questions open. They were settled on 2026-12-15:

| Question | Decision | Where |
|---|---|---|
| Can a catalogue mix XSLT and Lua? | No. A mixed catalogue fails to load. | [§5.4](#54-engine-selection) |
| Can GML features share geometry? | Yes (§10b-10.1.4). The GML view keys spatial records by geometry, and readers resolve geometry by reference. | [§5.1](#51-the-data-view-iportrayaldataview), [§5.2](#52-reader-changes-gml) |
| When does a workaround apply to a newer edition? | Whenever its defect is present. Editions are documentation, not the switch. | [§6](#6-workaround-hooks) |
| Can S-411 use FeatureXML? | Not for upstream catalogues, whose rules match the source GML. The pass-through becomes hook H0. | [§6](#6-workaround-hooks), [§6.1](#61-existing-workarounds-mapped-to-hooks) |
| Gridded products? | Out of scope here; follow-up note below. | This section |

Settling them also found that several top-level rules are alternatives, not
passes; the selector now runs one entry rule ([§5.4](#54-engine-selection)).

**Follow-up: gridded products.** Gridded products have the same coupling.
`S102PortrayalCatalogue` runs `BathymetryCoverage.lua` by file name, outside
`main.lua` and the host functions, and parses its `CoverageColor` /
`LookupEntry` instructions. S-111 bundles an XSLT catalogue (`main.xsl`,
`SurfaceCurrent.xsl`, `select_arrow.xsl`) that we don't run; its arrows are
drawn in C#. A new S-102 edition that renamed or restructured its rules would
break. A separate design note should apply this note's principle to the
coverage pipeline: the engine follows `fileFormat`, rules are entered through
the entry rule, and a coverage feature reaches the rules through the same two
adapters.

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
