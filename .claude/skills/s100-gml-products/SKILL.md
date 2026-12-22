---
name: s100-gml-products
description: |
  Shared rules for every GML-encoded S-100 product in this repo (S-100
  Part 10b): S-122, S-123, S-124, S-125, S-127, S-128, S-129, S-131, S-201,
  S-411, S-412, S-421. Covers s100gml namespace tolerance, lat/lon axis
  order and the shared axis-order check, member/imember container
  shapes, xlink references, geometry-less features, the FeatureXML
  neutral form, XSLT portrayal via XslCompiledTransform, and the
  "upstream catalogue is byte-identical, adapt with an Adapter" rule.
  USE FOR: any change to a GML dataset reader, its data view or FeatureXML,
  its VectorPortrayalCatalogue subclass or PortrayalProfile, or its bundled content/SXXX
  catalogue; adding a new GML product. Load it together with the
  product's own skill (s122-…, s124-…, etc.), which carries only that
  product's specifics. DO NOT USE FOR: ISO 8211 products (s101-enc,
  s57-enc), HDF5 coverages (s102/s104/s111), or the Lua engine itself
  (s100-framework).
---

# GML-encoded S-100 products (Part 10b)

The per-product skills assume these rules and only record where a
product deviates. If a rule here and a product skill disagree, the
product skill wins for that product.

## Shared code — use it, don't fork it

| Concern | Type (namespace `EncDotNet.S100.Features` unless noted) |
|---|---|
| `gml:pos` / `posList` / curve / ring parsing | `GmlCoordinateParser` (Core/Gml) |
| Axis-order decision per dataset | `GmlCoordinateParser.AssessAxisOrder` → `AxisOrderCheck` |
| Dataset envelope | `GmlCoordinateParser.ReadEnvelope` |
| Geometry by reference (`xlink:href` → `gml:id`) | `GmlGeometryStore`, `GmlGeometryReferenceRules` (Core/Validation) |
| Declared edition / identification | `GmlDatasetIdentification` |
| `DatasetMetadata` from features | `GmlDatasetMetadata.Create` |
| Feature / info-type contracts | `IS100Feature`, `IS100InformationType`, `GmlReference`, `GmlSpatialAttribute` |
| Attributes, associations, spatial attributes of a feature / info type | `GmlObjectReader.Read` → `GmlObject` (Core/Gml) |
| Attribute tree (repeats, nesting, first-value accessors, Part 13 paths) | `S100AttributeSet`, `S100Attribute` (Core/Gml) |
| FeatureXML for XSLT rules | `FeatureXmlWriter` over an `IPortrayalDataView` (`EncDotNet.S100.Pipelines.Vector`) |
| Data filtering per render (hidden S-124 parts, S-412 not in force) | `FilteredPortrayalDataView` (Core/Pipelines/Vector/Portrayal), from `GetUndrawnFeatures` |
| Upstream catalogue defects (hooks H0–H5) | `PortrayalWorkaround` (`EncDotNet.S100.Portrayals`) on `PortrayalProfile.Workarounds`, e.g. `S201PortrayalWorkarounds.ListedValueCodes` (H3) |
| Portrayal catalogue | `VectorPortrayalCatalogue` (`EncDotNet.S100.Portrayals`, sealed); adapt upstream rules with an H1 overlay workaround |
| Engine + entry rule | `PortrayalEngineSelector` (Core/Pipelines/Vector), via `PortrayalProfile` on the `ProductRegistration` |
| Processor | `VectorDatasetProcessor<TFeature>` (`EncDotNet.S100.Datasets.Pipelines`) |
| XSLT execution | `XsltRuleExecutor`, `IXsltRuleSource` (Core/Pipelines/Vector) |
| Lua execution | `LuaRuleExecutor` + `PortrayalLuaDataProviderFactory` over `GmlPortrayalDataView`; `LuaContextParameterBindings` (Core/Pipelines/Vector/Lua) |
| Drawing-instruction parsing | `DrawingInstructionParser` (Core/Pipelines/Vector) — shared with S-101/S-123/S-131 |

A new GML product should be a reader + model + a thin
`VectorDatasetProcessor<TFeature>` subclass and a `Gml(...)` registration;
it needs no catalogue class unless the upstream rules need an adapter. If you find yourself writing
coordinate parsing, namespace sniffing or a FeatureXML writer inside a
dataset project, move it into Core instead.

## Encoding rules

1. **Namespaces.** Tolerate every `s100gml` variant seen in published
   samples — `http://www.iho.int/s100gml/5.0` (canonical),
   `http://www.iho.int/s100gml/1.0`, and
   `http://www.iho.int/S100/profile/s100gml/1.0`. Never hard-code one.
   GML itself is `GmlNamespaces.Gml` (3.2).
2. **Axis order.** `EPSG:4326` positions are **lat lon** (Part 10b
   §6.2). Decide the order **once per dataset** with
   `AssessAxisOrder` (anchored on `gml:boundedBy/gml:Envelope`) and
   pass it to every parse call, so one dataset is never split between
   orders. Attach the returned `AxisOrderAssessment` to the dataset
   model so the viewer can surface it.
3. **Separators.** `posList` tokens may be whitespace- or
   comma-separated (producer bug seen in S-122/S-128 data); the shared
   parser handles both — don't regress it.
4. **Containers.** Support the XSD-canonical `<member>` / `<imember>`
   wrappers *and* the inline `<members>` / `<imembers>` containers.
   Iterate descendants of the dataset root and match by type code.
5. **Prefer namespace-driven feature recognition** — any member child
   in the application-schema namespace is a feature, and information
   types are discriminated against the FC's small, closed info-type
   set. S-123, S-127, S-128 and S-201 work this way. S-122, S-124, S-125,
   S-129 and S-411 still use hard-coded `FeatureTypeCodes` sets: don't
   copy that into a new reader, and keep those sets in step with the FC
   when you touch them.
6. **Attributes and references.** Read every feature and information
   type through `GmlObjectReader.Read`; never hand-roll attribute or
   reference parsing in a reader. It keeps every attribute in encoded
   order (repeats, nesting, unknown codes), every `xlink:href` with its
   role name, `arcrole` and `xlink:title` verbatim, and an enumeration's
   `code="…"` as the value with the text as `Label` (Part 10b
   §10b-8.2.4). Typed models read the tree with the first-value
   accessors, `GetValues`, `GetComplex` or `ResolvePath`; they don't
   re-parse the XML. Keep feature references and information references
   distinguishable all the way into FeatureXML so XSLT rules can resolve
   them.
7. **Geometry by reference.** A geometry property may carry only
   `xlink:href="#id"` naming a shared geometry (Part 10b §10b-10.1.4);
   inline geometry wins when both are present (§10b-11.3.1). Every reader
   calls `GmlGeometryStore.ResolveGeometryReferences(root)` right after
   loading, before parsing geometry, keeps the result on the dataset's
   `UnresolvedGeometryReferences`, and its rule pack includes
   `GmlGeometryReferenceRules.UnresolvedReferences` (`{product}-GML-GEOM-REF`).
   Before resolving, the reader calls `GmlEncodingInspection.Inspect` and keeps
   the result on the dataset's `Encoding`; the pack includes
   `S158Part100GmlRules.For` (S-158:100 Part 10b: coordinate ranges and
   counts, references, header, CRS). Don't write those rules per product.
   A new reader must do the same.
8. **Geometry-less features are normal** (aggregations, associations,
   authorities, cancellations, container objects). Never synthesise
   geometry; renderers and pick must tolerate its absence.
9. **Time validity is UTC** (`fixedDateRange`, `periodicDateRange`,
   etc.). Do not coerce to local time at the source; convert only for
   display.
10. **Don't recompute producer values** — keep the reader FC-faithful;
   typed convenience views live in separate model types, not in the
   parser.

## Portrayal

- XSLT portrayal runs on .NET's `XslCompiledTransform` (XSLT 1.0 +
  `msxsl`). Keep rules within what it supports.
- FeatureXML is written by one `FeatureXmlWriter` (Part 9 §9-7) from the
  data view, never by a product class: `<Dataset><Points>`, `<Features>` and
  `<InformationTypes>`, with associations as `<role featureRef="…"/>` /
  `<role informationRef="…"/>` — upstream rules commonly walk
  `/Dataset/InformationTypes/*[@id=$ref]`. Feature selection that is data
  filtering belongs in `GetUndrawnFeatures` (applied as a
  `FilteredPortrayalDataView` to both engines), not in a FeatureXML source.
- **Bundled catalogues under
  `src/EncDotNet.S100.Specifications/content/<SXXX>/` are
  byte-identical to upstream.** Never edit them in place. When the
  upstream rules need adapting to this codebase's display-list dialect,
  add a wrapper XSLT as an embedded resource in the **dataset project**
  (`src/EncDotNet.S100.Datasets.S411/Adapter/main.xsl`,
  `src/EncDotNet.S100.Datasets.S128/Adapter/outlineOnly.xsl`), serve it
  through a `CatalogueOverlayHook` workaround with a defect check (an
  upstream file hash, a missing file, or text the defect leaves), add the
  workaround to `PortrayalWorkaroundRegistryTests`, and note it in the
  product skill (few `content/<SXXX>/` folders have a README).
- **Listed values** may arrive encoded as labels rather than codes. When
  the upstream XSLT matches numeric codes, normalise in a data-view
  decorator registered as an H3 workaround on the product's profile
  (`S201PortrayalWorkarounds.ListedValueCodes` wrapping
  `S201ListedValueDataView` is the reference), so both engines see codes.
- Many upstream PCs ship a **Day-only** colour profile; Dusk/Night is
  then a no-op. Don't edit upstream `colorProfile.xml`; synthesise a
  palette in code if one is needed and document it.
- **The catalogue picks the engine, not the product.** Every rule file
  `xslt` runs XSLT (Part 9), every rule file `lua` runs Lua (Part 9a;
  `fileFormat` per Part 9 §9-13.3.31, case-insensitive); a mix fails to
  load (§9a-10, §9a-13). Exactly one entry rule runs: the profile's
  `EntryRule` (S-201 `main_PaperChart`, S-421 `main_Simplified`), else
  `main`/`mainRule`, else the only top-level rule. So any GML product
  draws with a Lua catalogue through the shared host API, and S-123 and
  S-131 (Lua bundled) with an XSLT one. S-122, S-123, S-127 and S-131
  bundle Lua catalogues; S-122, S-123 and S-127 need no product portrayal
  code at all. `PortrayalCatalogueSwapTests` checks
  every registered vector product against minimal catalogues of each
  kind in `tests/EncDotNet.S100.Pipelines.Tests/TestCatalogues/`.
- Product seams are portrayal workarounds on the profile: **S-411**
  passes its original GML through to XSLT (H0 `s411.source-gml-input`,
  via `VectorDatasetProcessor.SourceDocument`) and overlays
  `Adapter/main.xsl` (H1 `s411.adapter-main-rule`); **S-128** overlays
  `outlineOnly.xsl` (H1); **S-412** serves the renamed wave-height rule
  (H1); **S-201** normalises listed values (H3). **S-125** adds a
  supplemental S-101 Lua stage alongside its status-only XSLT catalogue
  (a library choice, not a workaround). A workaround applies only while
  its defect check finds the defect; applied ones are part of the content
  scope (`|wa:<ids>`) and listed by `IPortrayalWorkaroundSource`.
- XSLT `xsl:include`s resolve through the catalogue's generic rule
  resolver: overlay files first, then pre-fetched rule files
  case-insensitively (upstream includes often mismatch case), then
  undeclared includes fetched from `Rules/<sub-path>` or by bare file name
  (`IAssetSource.FindPathIgnoringCase`).

## Tests and docs

- Every new public API or bug fix gets an xunit test in
  `tests/EncDotNet.S100.Datasets.SXXX.Tests/`. Synthetic GML fixtures
  live under `tests/datasets/SXXX/`. Check licensing before copying any
  third-party sample in; default is don't.
- Cite the product spec section (and Part 10b § for encoding concerns)
  in XML doc comments on spec-derived constants, element names and
  feature codes, and in PR descriptions.
