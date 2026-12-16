---
name: s122-marine-protected-areas
description: |
  S-122 Marine Protected Areas (Edition 2.0.0, GML) specifics for this
  repo: the S-123-mislabelled official sample and productIdentifier
  detection, the UKHO lon-lat trial dataset, and the Day-only upstream
  Lua portrayal catalogue. USE FOR: changes under
  src/EncDotNet.S100.Datasets.S122/, tests/EncDotNet.S100.Datasets.S122.Tests/,
  src/EncDotNet.S100.Specifications/content/S122/,
  S122DatasetProcessor, or the S-122 product registration; marine
  protected, restricted or regulated areas. Load s100-gml-products too.
  DO NOT USE FOR: S-127 restricted/regulated areas (s127-marine-services),
  S-124 (s124-nav-warnings), S-125 (s125-aton), S-101 ENC (s101-enc).
---

# S-122 Marine Protected Areas

Load `s100-gml-products` too; this skill records only S-122 specifics.

## Code map
- Reader/model/catalogue: `src/EncDotNet.S100.Datasets.S122/`
  (`S122DatasetReader`, `S122Dataset`; no catalogue class — the
  processor opens the plain `VectorPortrayalCatalogue`, no adapter).
- Processor: `src/EncDotNet.S100.Datasets.Pipelines/S122DatasetProcessor.cs`.
- Product detection: `S100Products.S122` in
  `src/EncDotNet.S100.Datasets.Pipelines/Registry/S100Products.cs`.
- Bundled FC 2.0.0 + PC 2.0.0: `src/EncDotNet.S100.Specifications/content/S122/`.
- Official sample: `tests/datasets/S122/122TESTDATASET.gml`.
- Synthetic fixture covering every rule: `tests/datasets/S122/synthetic_ed2_lua.gml`
  (snapshot in `tests/EncDotNet.S100.Pipelines.Tests/Snapshots/Portrayal/S122/`,
  render baseline in `S122RenderingTests`).

## Spec anchors
- Canonical: **S-122 Edition 2.0.0** (FC 2.0.0 + published XSD; verify
  attributes against both before adding them). Only the Ed 1.0.0 PDF is
  in `docs/`.
- Upstream PC: iho-ohi/S-122-Product-Specification-Development.

## S-122 quirks
1. **Detection is identifier-driven.** The official 2.0.0 sample's
   root is `<S123:DataSet xmlns:S123="http://www.iho.int/S123/gml/1.0">`
   — the S-123 namespace. `S100Products.S122` therefore also matches on
   `<productIdentifier>` containing `S-122`; keep that fallback.
   `S100Products.S123` decides on the declared productIdentifier when there
   is one, so it rejects this sample (see `s123-marine-radio-services`).
   Because the reader keys on the root's own namespace, it accepts
   whatever namespace the root declares.
2. **UKHO trial dataset (GBNPI12200002045) is lon-lat** in `posList`
   while its `gml:Envelope` is correctly lat-lon. The shared
   `AssessAxisOrder` catches it; this dataset is the reason that check
   exists (#650).
3. **Comma-separated `posList` tuples** occur in real S-122 data.
4. The reader matches features and information types against an
   FC 2.0.0 type-code list in `S122DatasetReader`
   (`FeatureTypeCodes` / `InformationTypeCodes`); update those lists if
   the FC changes.
5. `TextPlacement` may attach to a referenced feature instead of
   carrying its own geometry.

## Portrayal
- `content/S122/2.0.0/{fc,pc}` is the final Edition 2.0.0 FC and PC from
  iho-ohi/S-122-Product-Specification-Development tag `ed2.0.0`
  (provenance in `content/S122/README.md`), byte-identical, CRLF kept.
- The PC is **Lua** (Part 9a): `main.lua` (S-101-style `PortrayalMain`)
  requires the rule named after `feature.Code`, falling back to
  `Default.lua`. It runs on the generic host (`PortrayalLuaDataProvider`
  over `GmlPortrayalDataView`) with **no S-122 portrayal code** and no
  adapter; the processor just needs the `ILuaEngine` the registration
  passes. Direct `new S122DatasetProcessor(...)` without an engine throws
  on portrayal.
- Output: dashed `CHGRN` boundaries, `MPAPoint` / `MPAInfare` / `MPAVTS`
  symbols, feature-name text (nameUsage 1), `Date`/`TimeValid` on dated features. No area
  fills. `DataCoverage` / `QualityOfNonBathymetricData` are null
  instructions; `TextPlacement.lua` is an upstream stub.
- Upstream defects (listed in `content/S122/README.md`): `CHDATD01` and
  `INFORM01` aren't bundled; `ProcessNauticalInformation` reads
  `information`, which S-122 `NauticalInformation` lacks; viewing groups
  used by the rules aren't declared in the PC. No workaround is applied.
- `colorProfile.xml` has only a `Day` palette, so Dusk/Night is a
  no-op for S-122.
