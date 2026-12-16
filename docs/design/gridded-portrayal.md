# Encoding-independent portrayal for gridded products

> Status: **Proposed.** No production code yet. This note applies the
> [encoding-independent portrayal](https://github.com/philliphoff/EncDotNet.S100/blob/claude/friendly-ritchie-hbpe94/docs/design/encoding-independent-portrayal.md)
> design (the "vector note" below) to the coverage pipeline. The vector note
> lists gridded products as a non-goal and asks for this note in its §10.
> Its section numbers are cited as "vector note §n".

A gridded product should render with any portrayal catalogue (PC) registered
for it, whether its rules are Lua (S-100 Part 9a) or XSLT (Part 9), without
code changes. The catalogue decides which colours, symbols and value ranges
are drawn. The host keeps doing the per-cell work: sampling, reprojection,
thinning and rasterising.

## 1. Problem

The coverage pipeline couples the rule language, the rule file names and the
rule output format to each product, as the vector pipeline does:

| Product | PC we bundle | Rule language | What runs today | How the output reaches the renderer |
|---|---|---|---|---|
| S-102 Ed 3.0.0 | PC 3.0.0 (build 20241216): `main.lua`, `BathymetryCoverage.lua`, `QualityOfBathymetryCoverage.lua` and the three standard library files | Lua | `S102PortrayalCatalogue` finds the rule file whose name contains `BathymetryCoverage`, runs it alone with a stub `featurePortrayal` and a fake `feature = { Code = 'BathymetryCoverage' }`, and calls `BathymetryCoverage(...)` directly. `main.lua`, `PortrayalMain` and the Part 13 host functions are never used. | A private parser reads each captured `AddInstructions` string for `CoverageColor`, `LookupEntry` and `CoverageFill` and builds a `CoverageColorScheme`. |
| S-111 Ed 2.0.0 | PC 2.0.0 (build 20240801): `main.xsl`, `SurfaceCurrent.xsl`, `select_arrow.xsl`, `SCAROW01`–`09` | XSLT | Nothing runs. `S111SpeedBandReader` opens `select_arrow.xsl` as XML, finds the file by name, and reads its `<lookup>` literals and three `xsl:variable` constants. | `S111PortrayalCatalogue` turns the parsed table into a `CoverageSymbolScheme`. Arrows are drawn by `MapsuiCoverageArrowRenderer` and `SkiaCoverageArrowRenderer`. |
| S-104 Ed 2.0.0 | None. IHO publishes no S-104 PC (`content/S104/pc/` holds only `.gitkeep`). | None | `S104CoverageStyle`, defined in code (`S100Products.S104Portrayal`, `PortrayalBasis.Application`). | Station gauges and isolines from code. |
| Weather grids (GRIB2, NetCDF) | None | None | `WeatherCoverageStyle` and its subclasses, defined in code. | Code. |

The consequences:

1. **A new S-102 PC edition can break portrayal.** Renaming
   `BathymetryCoverage.lua`, moving the band logic into a shared helper,
   reading a feature attribute, or splitting one instruction across several
   `AddInstructions` calls in a different order would break the rule
   lookup or the parser. A rule that called any host function would fail,
   because the stub defines none.
2. **A new S-111 PC edition can break portrayal silently.** The reader
   depends on the literal layout of `select_arrow.xsl`: `<lookup>` children,
   label prefix `SurfaceCurrentSpeedBand`, three named variables. A
   catalogue that computes a band in XSLT, or one written in Lua, gives an
   exception or no arrows.
3. **The rule language is fixed per product.** S-98 Ed 3.0.0 §7.1 requires
   an S-100 ECDIS to "at least support Lua based portrayal catalogues" for
   the products it lists, which include S-111. A Lua S-111 PC would need a
   rewrite of `S111PortrayalCatalogue`.
4. **Neither instruction parser knows coverage instructions.**
   `DrawingInstructionParser` (Lua strings) and `Part9DisplayListReader`
   (XSLT display lists) have no case for `CoverageFill`, `LookupEntry`,
   `CoverageColor`, `NumericAnnotation`, `SymbolAnnotation` or
   `coverageInstruction`.
5. **Catalogue resolution is unversioned.** Both processors call
   `GetProvider("S-102")` or `GetProvider("S-111")`; only S-101 goes through
   `CatalogueEditions` (vector note §1, point 4).

## 2. Goals and non-goals

Goals:

- **G1 — Drop-in catalogues.** Registering an S-102 or S-111 PC, bundled,
  chosen in the Edition chooser or supplied as a custom catalogue, renders
  the product with no code change, in either rule language.
- **G2 — One instruction model.** Coverage drawing instructions (Part 9
  §9-12.7, Part 9a §9a-11.2.2.7) are parsed once into a typed model, from
  either engine, and mapped onto `ICoverageStyle`.
- **G3 — Same engine adapters as vector products.** A coverage feature
  reaches the rules through the vector note's Lua data provider and
  FeatureXML writer, not through product code.
- **G4 — No performance regression** in coverage load, render, pan and zoom,
  and time-step changes.

Non-goals:

- **S-104 and the weather grids.** They have no S-100 PC. Their code-defined
  styles stay as they are. If IHO publishes an S-104 PC, it is registered
  and the code-defined style becomes the fallback.
- **Enhanced Safety Contour and Water Level Adjustment** (S-98 Ed 3.0.0
  Appendix D). S-98 says these are "not currently integrated with the
  existing S-100 portrayal mechanisms" (§D-1) and specifies them as host
  behaviour. `S102DepthLines` and `S102DepthAdjuster` stay host code
  ([§5.5](#55-what-stays-host-behaviour)).
- **Per-cell evaluation in the rule engine.** Part 9 §9-11.1.12 has the rule
  match the coverage *feature* and return a lookup table; the host fills
  each cell. Rules never see grid values.
- Rendering changes. The renderers keep consuming `CoverageColorScheme` and
  `CoverageSymbolScheme`.

## 3. Constraints

- **Upstream catalogues stay byte-identical.** The bundled S-102 and S-111
  PCs match the IHO copies in the S-164 repository
  ([§10](#10-sources)) except for line endings.
- **Rules run per feature, not per cell.** A coverage feature is a dataset's
  feature instance (for example `BathymetryCoverage.01`); a dataset has one
  to a few. Rules run again only when the context parameters or the palette
  change.
- **Coverage instructions are stateful.** Part 9a §9a-11.2.2.7:
  `CoverageColor`, `NumericAnnotation` and `SymbolAnnotation` set state;
  `LookupEntry` closes one lookup entry and resets that state;
  `CoverageFill` (§9a-11.2.1) consumes the accumulated entries and "must
  clear the coverage lookup list upon completion". The S-102 rule sends
  each entry in its own `AddInstructions` call and `CoverageFill:depth`
  in a later one. Through `PortrayalMain` they reach the host as one
  `;`-joined string (`main.lua` joins `featurePortrayal.DrawingInstructions`
  before `HostPortrayalEmit`), so the parser can't rely on call boundaries.
- **Both Lua engines produce identical output** (`LuaEngineDifferentialTests`).
- **The pipeline is synchronous after pre-warm.** `ICoverageStyle.ResolveColorScheme`
  and `ResolveSymbolScheme` read cached state; `SwitchPaletteAsync` does the
  I/O. The new path keeps that contract.

## 4. Decision overview

```text
 HDF5 reader (S-102, S-111; any DCF)                 unchanged
        │
        ▼
 CoveragePortrayalDataView : IPortrayalDataView      features = coverage feature instances
   feature-level attributes only; no spatial records;  values stay in ICoverageSource
        │
        ├───────────────────────────────┐
        ▼                               ▼
 FeatureXmlWriter                 PortrayalLuaDataProvider       vector note §5.3, shared
 primitive="Coverage"             (Part 13 host functions)
        │                               │
        ▼                               ▼
 XsltRuleExecutor                 LuaRuleExecutor (PortrayalMain)
        └───────────────┬───────────────┘
                        │  PortrayalEngineSelector from RuleFile.FileFormat (vector note §5.4)
                        ▼
              CoverageInstruction (typed: lookup entries, fill attribute, plane, priority)
                        │
                        ▼
              CatalogueCoverageStyle : ICoverageStyle
                CoverageColorScheme · CoverageSymbolScheme · display plane
                        │
                        ▼
              existing coverage pipeline: sampling, thinning, S-98 rules, renderers
```

The catalogue chooses the engine and produces the lookup table. The product
registration contributes only host behaviour that S-100 leaves to the host:
the S-102 safety contour and data limit, relief shading, S-111 thinning
parameters, legend captions and water-level adjustment.

## 5. Design

### 5.1 Engine selection and the entry rule

Coverage catalogues use the vector note's `PortrayalEngineSelector`
unchanged: the engine follows the `fileFormat` of the top-level rules (Part 9
§9-13.3.31, compared case-insensitively; the S-102 PC writes `LUA`, the S-111
PC `XSLT`), and exactly one entry rule runs (vector note §5.4). For the
bundled catalogues that is `main.lua` (`id="main"`) and `main.xsl`
(`id="1"`, the only top-level rule).

`S102PortrayalCatalogue`'s file-name search for `BathymetryCoverage` and
`S111PortrayalCatalogue`'s search for `select_arrow` are deleted.

### 5.2 The coverage data view

`CoveragePortrayalDataView` implements the vector note's
`IPortrayalDataView` over a gridded dataset:

| Part 13 / Part 9 concept | What the view returns |
|---|---|
| Feature handles (`HostGetFeatureIDs`, Part 13 §13-8.2.1.1) | One per feature instance group: `BathymetryCoverage.01` … `.NN`, `SurfaceCurrent.01` … `.NN`. The external id is the HDF5 group name. When the reader supports it, `QualityOfBathymetryCoverage.01` is added, whose rule emits a `NullInstruction`. |
| Feature code | The feature container name (`BathymetryCoverage`, `SurfaceCurrent`), which is the feature catalogue code. |
| Simple attributes | Feature-level and instance-level metadata attributes that the feature catalogue binds to the feature type (S-100 Part 10c §10c-9). Grid values are not attributes of the view. |
| Information types and associations | None for S-102 and S-111 today. The interface allows them. |
| Spatial associations (`HostFeatureGetSpatialAssociations`) | Empty. Part 13 §13-8.1.1.2 lists no coverage spatial type ("Point", "MultiPoint", "Curve", "CompositeCurve" or "Surface"), and the rules need none. |

The FeatureXML writer emits each feature with `primitive="Coverage"` (Part 9
§9-7.2, `GeometricPrimitive`), which is what the S-111 `SurfaceCurrent.xsl`
template matches (`SurfaceCurrent[@primitive='Coverage']`). Attributes are
written as for vector features. No grid values are written.

The view is built from the reader's metadata, not from the value arrays, so
it works with deferred S-111 reads (`S111ReadOptions.DeferValueReads`) and
for every data coding format.

### 5.3 Coverage instruction model

A new `CoverageInstruction : DrawingInstruction` in
`Core/Pipelines/Vector`, emitted by both parsers:

```csharp
public sealed class CoverageInstruction : DrawingInstruction
{
    public required string AttributeCode { get; init; }          // CoverageFill attributeCode
    public string? UnitOfMeasure { get; init; }                  // CoverageFill uom
    public CoveragePlacement? Placement { get; init; }           // centre | directPosition
    public required IReadOnlyList<CoverageLookupEntry> Lookup { get; init; }
}

public sealed record CoverageLookupEntry(
    string Label,
    NumericRange Range,                    // lower, upper, closure (S-100 Part 1 §1-4.5.3.4)
    CoverageColorSpec? Color,              // start token/transparency, optional end token, pen width
    NumericAnnotationSpec? Digits,
    SymbolAnnotationSpec? Symbol);         // symbolRef, rotation/scale attributes and factors, rotationCRS
```

Viewing group, display plane, drawing priority and scale limits come from the
state commands, as for other instructions.

- **Lua strings.** `DrawingInstructionParser` gains the four coverage state
  commands and the `CoverageFill` drawing command, with the state rules in
  [§3](#3-constraints). The parser works on the `;`-joined emit string, so it
  doesn't depend on how the rule split its `AddInstructions` calls.
- **XSLT display lists.** `Part9DisplayListReader` gains
  `coverageInstruction` with its `coverageFill`, `lookup`, `range`, `color`,
  `symbol` and `numericAnnotation` children, following the S-100
  presentation schema. The bundled S-111 rules write `defaultScaleFactor` on
  `<symbol>`, where the Part 9 model (§9-12.7.4.5) names the attribute
  `defaultScale`; the reader follows the presentation schema, and the
  implementation must check which one it allows before deciding whether this
  is a catalogue defect ([§6](#6-workarounds)).

### 5.4 Mapping onto `ICoverageStyle`

`CatalogueCoverageStyle : ICoverageStyle, IPortrayalCatalogue` replaces
`S102PortrayalCatalogue` and `S111PortrayalCatalogue`. On
`SwitchPaletteAsync` it loads palettes and rule sources (as today). On
`ResolveColorScheme` / `ResolveSymbolScheme` it runs the entry rule once per
context-parameter set, caches the `CoverageInstruction`s, and maps them:

| Lookup entry content | Maps to | Notes |
|---|---|---|
| `Color` with one token | `ColorBand` in `CoverageColorScheme`, colour resolved in the active palette | Transparency is applied to the resolved colour. |
| `Color` with start and end tokens (a ramp) | `ColorBand` with an end colour | New on `ColorBand`. Part 9 §9-12.7.4.3 asks for interpolation in CIE xyL; the renderer does it per cell. No bundled catalogue uses ramps yet. |
| `Symbol` | `SymbolBand` in `CoverageSymbolScheme` | `scaleAttribute` and `scaleFactor` give `ScaleByValue` and `ScaleFactor`; `defaultScale` gives a fixed scale; `rotationAttribute` gives `RotationFieldName`. |
| `Digits` (numeric annotation) | Not supported in phase 1 | Logged once per catalogue. No bundled catalogue uses it. |
| No portrayal element | Dropped | Alert-only entries (Part 9 §9-12.7.3); alerts are out of scope here. |

Two model changes follow:

- **Interval closure.** `ColorBand` and `SymbolBand` only test
  `[min, max)`. The S-102 and S-111 rules use `geLtInterval`,
  `geSemiInterval` and `ltSemiInterval`, which fit, but a catalogue can use
  any `S100_IntervalType`. The bands carry a closure, and `Resolve` honours
  it.
- **Display plane and priority.** The S-102 rule says
  `ViewingGroup:13030;DrawingPriority:3;DisplayPlane:UnderRadar`; S-111 uses
  viewing group 33060, plane `UnderRadar`, priority 10. Today these are
  ignored and the product registration's `S98DisplayPlane` decides the
  stacking. The style exposes them; the registration's value still wins
  where S-98 rules need it, so stacking doesn't change in this work.

The renderers and `CoveragePipeline` are unchanged apart from closure and
ramps.

### 5.5 What stays host behaviour

These are product features in S-100 terms, not portrayal rules, so they stay
in the product registration or processor and are not workarounds:

| Behaviour | Product | Why it isn't in the catalogue |
|---|---|---|
| Safety contour traced from the grid (`S102PortrayalCatalogue.SafetyContourStyle`, `S102DepthLines`) | S-102 | S-98 Ed 3.0.0 Appendix D-1 specifies the Enhanced Safety Contour outside the S-100 portrayal mechanism. |
| Coverage limit line (`CoverageLimitStyle`) | S-102 | Appendix D-1 asks for a boundary line in `DEPWL` around S-102 coverage. Today we draw a dashed `CHGRD` line. Aligning it is [#2091](https://github.com/philliphoff/EncDotNet.S100/issues/2091)'s concern. |
| `NODTA` fill of no-data cells (`RenderNoDataFill`) | S-102 | The rule emits no lookup entry for fill values; Part 9 §9-11.1.12 fills only cells with data. The fill is a standalone-viewing option and stays off in the viewer. |
| Relief shading (`S102Relief`), water-level adjustment (`S102DepthAdjuster`) | S-102 | Display aids and S-98 Appendix D-1.1 / D-2. |
| Thinning (`SymbolThinning`, `NominalSymbolLengthMillimetres`, `MaxSymbolToSpacingRatio`) | S-111 | S-98 Ed 3.0.0 §12.1 and Appendix G leave thinning to the host. |
| Context-parameter clamping (`Shallow ≤ Safety ≤ Deep`) | S-102 | Becomes part of the shared context-parameter table (vector note §5.6). The PC's own `<validate>` expressions declare the same invariant. |
| Legend captions (`SafetyContourCaption`, `S111PortrayalCatalogue.LegendCaption`) | S-102, S-111 | Legend text comes from the lookup labels; the captions are SoundCharts' own. |

### 5.6 S-111 arrows: the catalogue replaces the band table, the renderers stay

The issue asks whether the catalogue's arrows replace or complement the C#
arrows. The decision is:

- **Replace** `S111SpeedBandReader` and the hand-built band table. The
  catalogue's `coverageInstruction` decides which symbol, which rotation
  attribute and which scale apply to each speed range. A new S-111 PC, XSLT
  or Lua, then changes the arrows with no code change.
- **Keep** `MapsuiCoverageArrowRenderer`, `SkiaCoverageArrowRenderer` and
  `SymbolThinning` as the way symbols are drawn. They already draw the
  catalogue's `SCAROW` SVGs, at the catalogue's scale, in the catalogue's
  palette CSS. Placement follows Part 9 Table 9-2 (`directPosition` for DCF
  2 and DCF 3), which is what they do now.

So the catalogue *drives* the C# arrows. There is no second, catalogue-drawn
arrow layer. A `SymbolAnnotation` with `rotationCRS` `PortrayalCRS` (the
Part 9a default) instead of `GeographicCRS` would need a rotation relative
to the screen; the renderers support only geographic rotation today and log
the case.

## 6. Workarounds

The vector note's workaround registry (vector note §6) applies unchanged. The
known candidates:

| Candidate | Product | Hook | Decision |
|---|---|---|---|
| `defaultScaleFactor` versus `defaultScale` on `<symbol>` | S-111 | H5 (instruction transform) or none | None if the presentation schema allows `defaultScaleFactor`; otherwise a workaround that reads it, with a test that fails when upstream fixes the name. |
| `$speed` and `$direction` computed in `select_arrow.xsl` from a feature-level `surfaceCurrentSpeed` the feature doesn't have | S-111 | None | Unused by the output; harmless. |
| `INDEX_OF_TIMES` parameter in `main.xsl` | S-111 | None | Residual from Ed 1.0.0 per the catalogue's own comment; not bound. Time-step selection stays in `S111DatasetProcessor`. |

No S-102 workaround is expected: the bundled PC is the standard Part 9a
library plus two short rules.

## 7. Performance

- Rules run once per feature per context-parameter or palette change, not
  per render, and not per cell. For S-102 that's one `PortrayalMain` call
  over one or a few features. The cost is creating a Lua context and loading
  the standard library (about 2,300 lines of Lua), which the vector path
  already pays once per catalogue. The style caches the resulting schemes by
  context-parameter values and palette.
- S-111 changes from parsing one XML file to running one XSLT transform per
  catalogue load. Time-step changes don't re-run it: the lookup table
  doesn't depend on the time step.
- Per-cell work (sampling, `Resolve`, rasterising, thinning) is unchanged.
  Closure handling adds one branch per band test.
- Gate: PerfRunner coverage scenarios and `viewer-stress` time-step
  scrubbing, against a baseline recorded before phase G1, as in vector note
  §7.

## 8. Migration plan

These phases follow the vector note's P1–P3, which provide the data-view
interface, the Lua provider, the FeatureXML writer and the engine selector.

| Phase | Work | Done when |
|---|---|---|
| **G0 Safety net** | Golden snapshots of the resolved `CoverageColorScheme` (S-102: Day, Dusk, Night; two and four shades) and `CoverageSymbolScheme` (S-111, every palette); coverage PerfRunner baseline. | Snapshots and baseline committed. |
| **G1 Instruction model** | `CoverageInstruction` and lookup types; both parsers; closure on `ColorBand` and `SymbolBand`; ramp end colour. | Parser tests from the Part 9a examples (§9a-11.2.2.7, including the wind-arrow `SymbolAnnotation` example) and from the bundled rules' output. |
| **G2 Data view** | `CoveragePortrayalDataView` for S-102 and S-111 (gridded, DCF 3 and station series). | Unit tests for feature ids, codes and attributes against the bundled feature catalogues. |
| **G3 S-102 through `PortrayalMain`** | `CatalogueCoverageStyle` with the Lua engine; delete the stub, the file-name search and the private parser. | G0 snapshots unchanged; `LuaEngineDifferentialTests` covers S-102. |
| **G4 S-111 through XSLT** | Same style with the XSLT engine; delete `S111SpeedBandReader`. | G0 snapshots unchanged; `S111RenderingTests` baselines unchanged. |
| **G5 Versioned catalogues** | S-102 and S-111 resolve through `CatalogueEditions.Select`, with bundled content in versioned folders (vector note §5.5). | The Edition chooser lists S-102 and S-111; a custom catalogue renders. |

**Swap test (G1 for coverages).** A test fixture ships two minimal coverage
PCs, one Lua and one XSLT, each emitting a fixed two-entry lookup table. For
S-102 and S-111 fixtures, each catalogue gives a scheme with both entries.

## 9. Alternatives considered

- **Keep the per-product code and update it per edition.** This is the least
  work now. It fails G1, and a Lua S-111 PC would need a new reader.
- **Run the rules per cell** (a feature per grid point). This matches neither
  Part 9 §9-11.1.12 nor Part 9a, which have the host apply the lookup table,
  and it would multiply rule calls by the cell count.
- **Draw S-111 arrows from catalogue instructions in a new layer**, next to or
  instead of the C# arrow renderers. The output would be the same symbols at
  the same positions, and we'd have to reimplement thinning and time-step
  selection on that path. The C# renderers already take a symbol scheme.
- **Parse coverage instructions inside each product style.** This is today's
  S-102 approach. It duplicates the stateful parsing and can't share it with
  a vector product that emits a coverage instruction.
- **Write grid values into FeatureXML** so XSLT could compute per-cell
  output. Part 9 doesn't ask for it, the S-111 rules don't read values, and
  it would cost a full grid serialisation per transform.

## 10. Sources

- S-100 Edition 5.2.1, `docs/specs/S-100 Ed 5.2.1_FINAL.pdf`: Part 9
  §9-7.2, §9-11.1.12, §9-12.7 (Table 9-2), §9-13.3.29–§9-13.3.33; Part 9a
  §9a-11.2.1, §9a-11.2.2.7, §9a-14; Part 13 §13-8.1.1.2, §13-8.2.1.
- S-98 Edition 3.0.0 (October 2026), downloaded from the IHO
  standards page: §6.1.1, §7.1, §11.2, §12, §12.1, Appendix D-1, Appendix G.
- S-102 PC 3.0.0 (build 20241216) and S-111 PC 2.0.0 (build 20240801), from
  `data/Catalogues/PortrayalCatalogues` in the
  [S-164 Sub-Group repository](https://github.com/iho-ohi/S-164-Sub-Group).
  They match `content/S102/pc` and `content/S111/pc` except for line endings.
- The IHO standards page lists S-102 Ed 3.0.0, S-104 Ed 2.0.0 and S-111 Ed
  2.0.0 (all December 2024) as current, so there's no newer gridded edition
  to check against. The S-164 repository has no S-104 PC.
- [S-102](https://github.com/iho-ohi/S-102-Product-Specification),
  [S-104](https://github.com/iho-ohi/S-104-Product-Specification-Development)
  and [S-111](https://github.com/iho-ohi/S-111-Product-Specification-Development)
  specification repositories, for the editions above. They hold no PC.

## 11. Follow-up work

Each item is one issue, in dependency order. G-items need the vector note's
P1–P3 first.

1. **Coverage instruction model and parsers** (G1): `CoverageInstruction`,
   `CoverageLookupEntry`; coverage state commands and `CoverageFill` in
   `DrawingInstructionParser`; `coverageInstruction` in
   `Part9DisplayListReader`; tests from Part 9a §9a-11.2.2.7.
2. **Interval closure and colour ramps on coverage bands** (G1): closure on
   `ColorBand` and `SymbolBand`, end colour with CIE xyL interpolation in
   the Skia and Mapsui coverage renderers.
3. **Coverage scheme snapshots and baseline** (G0).
4. **`CoveragePortrayalDataView`** (G2) for S-102 and S-111.
5. **Run the S-102 PC through `PortrayalMain`** (G3), and retire the stub
   and private parser in `S102PortrayalCatalogue`.
6. **Run the S-111 PC through the XSLT engine** (G4), retire
   `S111SpeedBandReader`, and settle the `defaultScaleFactor` question.
7. **Versioned S-102 and S-111 catalogues** through `CatalogueEditions`
   (G5).
8. **Read `QualityOfBathymetryCoverage`** in `S102DatasetReader` (DCF 9,
   S-98 Ed 3.0.0 §12), so the view can present it and its `NullInstruction`
   rule runs.
9. **Skills and READMEs**: in the `s100-framework` skill, replace "keep these
   paths separate" for coverage catalogues; update the `s102-bathymetry` and
   `s111-surface-currents` skills and the S-102 and S-111 project READMEs
   when G3 and G4 land.
