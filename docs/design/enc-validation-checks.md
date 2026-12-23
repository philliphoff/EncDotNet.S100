# ENC validation checks (S-58 and S-158:101) — Design Note

> Status: **In progress.** Slices 0a–0c, 1–4b and 6 are implemented
> (`S58Rules` with check 2000 and the §3.1, §3.2 and §3.4 Critical checks that
> run on the parsed cell; Annex C expected findings on converter output; the
> IHO test-cell harness; `S57DatasetProcessor.Validate()` runs S-58 only;
> `S58Rules.ExchangeSetRules`, every live §3.3 check, on an `S58ExchangeSet`
> and through `s100 validate CATALOG.031`;
> `S101DatasetRules` keyed to S-158:101, with all 71 of its Critical checks,
> the update, exchange-set and encoding ones reading `S101DatasetFiles` from
> `ValidationContext.Services`;
> `S158Part100Rules`, 64 S-158:100 Critical checks, replacing the `S101-R-*`
> rules; `S158Part100ExchangeSetRules`, 59 of the 69 S-158:100 checks of
> Parts 15 and 17, on any S-100 exchange set; `S158Part100GmlRules`, 22 of the
> 23 S-158:100 checks of Part 10b, on every GML product;
> `S158Part100Hdf5Rules`, 60 of the 66 S-158:100 checks of Part 10c, on S-102,
> S-104 and S-111 files). Slice 5 has started: all 42
> S-58 §3.1 Error checks, all 47
> §3.2 Error checks, all 204 §3.4 Error checks (S-58 Errors 296 of 296),
> all 113 S-58 Warnings,
> all 214 S-158:101 Error checks: all 34 on depths and hazards (DCEG §11 and
> §13), all 15 on tracks and routeing measures (DCEG §15), all 18 on
> regulated and restricted areas and lights (DCEG §16, §17, §19), all 23
> on attributes (DCEG §27–§29), all 17 on natural features (DCEG §5),
> all 14 on cultural features and landmarks (DCEG §6–§7), all 14 on
> ports (DCEG §8), all 9 on text placement and information types
> (DCEG §23–§24), all 23 on the general encoding rules (DCEG §2), all 14
> on datums and quality of survey (DCEG §3.9–§3.11 and `101_1043`), all 23
> on buoyage and quality of bathymetric data (DCEG §3.7–§3.8), and the
> rest of §3.3, §4.8, §10, §20 and §22. All 106 S-158:101 Warning checks
> run: `101_0005`, all 22 on the general encoding rules (PS §4.8,
> DCEG §2–§4), all 27 on natural features, cultural features, landmarks
> and ports (DCEG §5–§8), all 17 on water turbulence, depths and the seabed
> (DCEG §10–§12), all 17 on hazards, cables and pipelines (DCEG §13–§14),
> all 21 of DCEG §15–§27 and `101_2002` (Annex B §5.1.33). `101_0017` and
> `101_2002` read the feature records' `MASK` field.
> The S-57 update and encoding Criticals (26a, 27, 29, 30, 32–36b, 38, 536,
> 540b) run in `S58Rules.UpdateStepRules`, `UpdateFileRules` and
> `EncodingRules`, and 23, 548a and 555a in `S58Rules.Default` (S-58
> Criticals 141 of 143, with 547 from the generated S-57 Appendix A table). `EncodingRules` also holds 28, 90b, 90c and 520f;
> it runs on `S58EncodedFile`, a validation-only pass over the ISO 8211
> encoding that keeps the DDR, the DSSI counts and the subfield problems.
> Check 507 also covers the mandatory attributes that aren't enumerated,
> and `s100 validate --list-checks` reports each pack's implemented and live
> checks by class from the generated catalogues.
> Still open on the S-57 side: 1518a/b
> (S-62), and retiring `S57TopologyCheck` once the converters pass §3.1. The S-57 side of §3 below
> describes the state before slice 1. This note scopes the
> work to make the S-57 and S-101 validation rule packs follow the IHO's
> published validation checks, and to check the cells the S-101 → S-57 and
> NIS → S-57 converters write.

The library validates S-57 and S-101 cells with two small rule packs that
we wrote ourselves: about ten rules for S-101 and two for S-57. Neither
follows the IHO's check catalogues. S-58 is the catalogue for S-57 ENCs, and
S-158:101 is its successor for S-101. As a result, `s100 validate` can't tell
a producer whether a cell would pass the checks a hydrographic office runs.
Our own S-57 output has the same gap: the docs tell users to run S-58
somewhere else.

## 1. The standards

| Document | Edition | Covers | Where to get it |
|---|---|---|---|
| S-58 ENC Validation Checks | 8.0.0, October 2024 (in force) | S-57 Ed 3.1 cells and exchange sets | [ENCWG-S58-ENC-Validation-Checks](https://github.com/iho-ohi/ENCWG-S58-ENC-Validation-Checks): `S-58 Ed 8.0.0_FINAL.pdf` and test datasets |
| S-58 ENC Validation Checks | 9.0.0 (draft) | As above | Put to a Member State vote by IHO CL 43/2026; the vote closed 2 October 2026. The result isn't checked here. |
| S-158 Validation Checks – Introduction and Structure | 1.0.0, February 2025 | Check fields, syntax and classification shared by every S-158 part | iho.int |
| S-158:100 Universal Hydrographic Data Model Validation Checks | 1.0.0, February 2025 (2.0.0 in working draft, October 2026) | Generic S-100 checks: 324 data checks (Part 10a 111, 10c 66, 17 57, 7 35, 10b 23, 15 12, others 20) and 88 product-specification checks | [S-100-Validation-Checks](https://github.com/iho-ohi/S-100-Validation-Checks) `Documents/S-158-100/1.0.0/` (`.xlsx` fair copy) |
| S-158:101 ENC Validation Checks | 1.1.0, February 2026 (implementation version) | S-101 Ed 2.0.0 cells and exchange sets | [S-101-Validation](https://github.com/iho-ohi/S-101-Validation), `Published versions/`: an introduction PDF and the check list as `.xlsx` |
| S-158:401 | Draft | S-401 inland ENC | Not published |
| S-65 Annex B / Annex C | — | S-57 → S-101 and S-101 → S-57 conversion | Already followed by the translators |

Neither S-58 nor S-158 is about conversion. They define the checks a
validator must run on a cell. Conversion guidance is S-65 Annex B and Annex
C, and the translators already cite those.

## 2. What the catalogues contain

**S-58 8.0.0.** Checks are numbered 1 to about 2000, with letter suffixes,
and there are about 565 live checks (76 removed). Each has a description, a
message, a solution, a clause reference and a class: **C** (Critical),
**E** (Error) or **W** (Warning). Sections:

- §3.1 *S-57 data structure*: about 135 checks on ISO 8211 records,
  chain-node topology, `VRPT`, `FSPT` and RCIDs. Most Critical checks are
  here.
- §3.2 *ENC Product Specification*: about 115 checks on skin of the earth,
  `M_COVR`, `DSID` and `DSPM`, and scale.
- §3.3 *Exchange set level*: `CATALOG.031`, file names and updates.
- §3.4 *Use of the Object Catalogue*: about 310 checks, mostly of the form
  "for each *X* WITHIN / CROSSES / OVERLAPS *Y* where *attribute* …".
- §3.5 *Allowable attribute values*: one check, **2000**, which is a large
  table of the enumerated values allowed for each attribute on each object
  class, with mandatory markers `#` and `(#)`.

The counts are approximate; they come from the PDF's text. The test-dataset
repository has 34 synthetic cells (`AA3MSPAN`, `AA400001`–`AA400017`,
`AA500001`–`AA500018`), each with an expected-result report, and an index
that maps the Critical checks to the cell that triggers each one (257
rows).

**S-158:101 1.1.0.** 391 live checks (65 deleted). There are 71 Critical
Errors, 214 Errors and 106 Warnings. 354 cite S-101 Annex A (the Data
Classification and Encoding Guide), 22 cite the product specification and 15
cite Annex B. The `.xlsx` columns are Dev ID, Check ID (`101_0001` …),
Classification, Message, Description, Solution, Standards reference, Clause,
ISO 19157 Data Quality Measure, Introduced / Modified / Deleted, **S-58
Check(s)** and Linked Table.

Two of those columns shape this design:

- **S-58 Check(s).** 263 checks name the S-58 check they were derived from,
  247 distinct S-58 ids in all. The rest are new to S-101, for example
  loxodromic interpolation, display scales and `Chart1Feature`. This mapping
  lets the two packs share implementations where the logic carries over.
- **Linked tables.** Eight checks point to their own sheet, such as
  `101_1226` (allowed `natureOfSurface` and qualifying-term pairs) or
  `101_1236` / `101_1247` / `101_1261` (sounding, water-level effect and
  quality combinations). These sheets can be read by a program.

S-158:101 §5 says that S-158:100 generic checks also apply to S-101, except
the ones for arcs and splines and Parts 8 and 10b/c. S-158:98
interoperability checks also apply to data meant for an ECDIS. §8 sets the
default spatial tolerance to 1/CMFX, 1/CMFY and 1/CMFZ. §6 (application
order) still contains `???` placeholders.

## 3. What we have today

| Pack | Rules | Relation to the catalogues |
|---|---|---|
| `S101DatasetRules.Default` (`Datasets.S101/Validation`) | `S101-R-1.1`, `1.2`, `2.1`, `3.1`–`3.3`, `4.1`, `5.1`, `5.2`, `S101-PROJ-PARSE` | `S101-R-2.1` (duplicate FOID) is S-158:101 `101_0005`, though the classes differ: S-158 says Warning. The others are S-158:100-style generic checks: catalogue resolution, attribute bindings, enumerated domains, record references, ring closure and coordinate range. No rule id matches an IHO check id. |
| `S57PreTranslationRules.Default` (`Datasets.S57/Validation`) | `S57-R-1.1` (DSID/DSPM, CSCL > 0), `S57-R-1.2` (`M_COVR` present) | Close to S-58 checks in §3.2, but not keyed to them. `S57DatasetProcessor.Validate()` then translates the cell to S-101 and runs the S-101 pack on the result, relabelling its findings `S101-as-S57/…`. That isn't S-58: many S-58 checks test S-57 encoding that translation removes or repairs. |
| `S57TopologyCheck` (`Datasets.S57`) | Edge and node connectivity, area closure, skin-of-the-earth and `M_COVR` tiling on converter output | Overlaps S-58 §3.1 and §3.2, and its docs say it isn't S-58. |
| S-401 | None: `Validate()` returns `null` | Waiting for S-158:401. |

Other gaps:

- `ValidationSeverity` has `Info`, `Warning` and `Error`, but no
  **Critical**. Both catalogues use three classes, and Critical is the one
  that blocks a release.
- The packs cite `docs/design/non-gml-validation.md`, which was removed. The
  rule-id scheme and the S-57 relabelling are only explained there.
- S-65 Annex C names just one S-58 check: **2000**, in 77 clauses. Where
  S-101 allows enumeration values that S-57 doesn't, Annex C tells producers
  to ignore the resulting Check 2000 errors. `S101ToS57Translator` has no
  way to mark those findings as expected.

## 4. Proposed design

### 4.1 Severity and identity

- Add `ValidationSeverity.Critical` above `Error`. The project is in
  preview, so change the enum rather than adding a parallel class property.
  `s100 validate` exits non-zero on Critical and Error, as it does on Error
  today. SoundCharts and the MCP tools show Critical as its own class.
- Key each rule to the IHO check it implements: `S58-1504a` and
  `S158-101-101_1226`. Keep `S101-R-*` and `S57-R-*` only for checks with
  no IHO counterpart, or remove them where an IHO check covers the same
  thing.
- Add to `IValidationRule` a reference to the source check: the standard,
  its edition and the check id, plus the clause it cites. The CLI and the
  viewer can then link a finding back to the catalogue entry.

### 4.2 The check catalogue as generated data

Treat each catalogue the way `tools/annexc-clauses` treats Annex C. A script
reads the user-downloaded `.xlsx` (S-158:101, S-158:100) or `pdftotext`
output (S-58) and generates a C# table with each check's id, class, cited
clause and S-58 parent. It also generates the linked tables (S-158:101) and
the Check 2000 table (S-58). The PDF and `.xlsx` aren't committed. This
gives us:

- one place for the check's class, so rules can't drift from the catalogue;
- a coverage report: "*n* of 565 S-58 checks implemented, by class", shown
  by `s100 validate --list-checks` and in the pack's README;
- an edition bump (S-58 9.0.0, S-158:101 1.2.0) as a regenerate-and-diff
  step.

The generated tables carry facts only: ids, classes, references and table
values. They hold no IHO message, description or solution text, and the
rules write their own finding messages. The S-58 and S-158 copyright notices
allow reproduction only with a statement that carries a permission number
from the IHO Secretariat. We've asked for one; if it's granted, #1841 adds
the IHO messages back.

### 4.3 S-58 pack for S-57

- A new `S58Rules` in `Datasets.S57/Validation` that runs on the S-57 model
  itself (`S57Document` plus the `S57Chart` chain-node topology from
  EncDotNet.S57), not on translated S-101. Base cells are validated after
  `S57UpdateApplicator` applies their updates. The update checks in §3.3
  (for example on `UPDN` and `ISDT`) see the base and the update chain
  together.
- Spatial checks use NetTopologySuite (already referenced by `Datasets.S57`)
  with an `STRtree` index for each object class. Most of the ~310 §3.4
  checks follow a few patterns, for example "*X* WITHIN / CROSSES / OVERLAPS
  *Y* where …". A small set of predicate helpers, declared once with
  tolerance 1/CMF, covers them, so rules are data plus one predicate. This
  isn't a general interpreter for the S-58 check syntax.
- Check 2000 is one table-driven rule built from the generated table. It
  comes first because Annex C depends on it (§4.5).
- Exchange-set checks (§3.3) run on `S58ExchangeSet`, a model of the
  catalogue, the files it lists and each base cell with its updates. It is
  read from disk apart from `S57ExchangeSetVerifier`, because 1012 and 1014
  need a set that the verifier can't open (no catalogue, or files outside
  `ENC_ROOT`). Check 1024a compares the catalogue limits with all `M_COVR`
  objects, to 10⁻⁶° at least: NOAA's limits include CATCOV 2 and are rounded
  to six decimals. With CATCOV 1 alone and a 1/COMF tolerance, 676 of its
  7,184 cells failed.
- When `S58Rules` covers the Critical checks, `S57DatasetProcessor.Validate()`
  returns S-58 findings only and stops the `S101-as-S57/` relabelling.
  Translation problems stay in `S57TranslationDiagnostics`, which is where
  they belong.

### 4.4 S-158:101 pack for S-101

- Key `S101DatasetRules` to S-158:101 ids and classes, and add checks from
  the catalogue starting with the 71 Critical Errors. Where a check has an
  S-58 parent that is already implemented, share the predicate helpers, but
  not the rule: the models and thresholds differ.
- Move the generic rules (`S101-R-1.x`, `3.x`, `4.1`, `5.x`) into an
  S-158:100 layer (Part 10a and Part 7) that any ISO 8211 S-100 product can
  reuse, keyed to S-158:100 ids (#1838, #1840). Only the parts S-158:101 §5
  applies to S-101 are in scope here: Part 4a, 5/5a, 7 and 10a without
  arcs, Part 11 and Part 17. Parts 10b and 10c, and the per-product
  S-158:1xx lists, are in #1839.
- The eight linked tables become generated lookup tables.
- Some checks span more than one file or dataset. The update and
  exchange-set checks (an update against its base cell, a cell against its
  catalogue entry) and the ISO 8211 update-field checks read an
  `S101DatasetFiles` from `ValidationContext.Services`: the base cell and
  update files, the catalogue's metadata for each and the support files.
  S-158:101 Ed 1.1.0 §6 also names inter-dataset checks between adjacent or
  intersecting cells (order 4), but its check list defines none yet (the
  table still says `???`); they can use the same seam. S-158:98 has a
  [rule set of its own](s158-98-interoperability-checks.md).
  Catalogues write a bounding polygon's `posList` in either axis order (the
  IHO test exchange sets put longitude first), so `101_0008` accepts both.

### 4.5 Annex C and converter output

- When `s100 s101 convert --to s57` writes a cell, it can run `S58Rules` on
  it. Add an `ExpectedBy` field to `ValidationFinding` (for example `S-65
  Annex C §4.8.10`). The translator fills it for Check 2000 findings on
  attributes whose Annex C clause allows them, so they're counted apart from
  real errors. Do the same for NIS → S-57.
- Run Check 2000 inside `S101ToS57Translator` too. Annex C says a value that
  fails Check 2000 doesn't convert, so the translator can drop it and say why
  in its diagnostics, instead of writing a cell that fails.
- Update the docs ([s101-to-s57.md](../s101-to-s57.md),
  [nis-to-s57.md](../nis-to-s57.md), the CLI page and the S-57 README) to
  report S-58 results, and drop the "isn't checked against S-58" caveat for
  the classes the pack covers.

### 4.6 S-158:100 Part 10b layer for the GML products

`S158Part100GmlRules` (`Core/Validation`) implements 22 of the 23 Part 10b data
checks (13 of 14 Critical, 5 of 5 Error, 4 of 4 Warning), and every GML pack
includes it (#2192). The typed models don't keep the XML, so each reader makes
one `GmlEncodingInspection` pass over it, before geometry references are
resolved, and the rules report from that. The
[Core README](../../src/EncDotNet.S100.Core/README.md#gml-encoding-checks) lists
the checks.

The readers accept GML that predates or doesn't use the S-100 5.x profile. The
checks were written for S-100 5.2, so each one was compared with S-100 Edition
4.0.0 Part 10b, which defines the older `s100gml/1.0` form:

- **Same rule in both editions:** `0163`, `0165`–`0174`, `0178`, `0180`, `0182`
  and `0183` run on both forms.
- **New or tightened in 5.x, so not run on the older form:** `0175` and `0176`
  (`xlink:title` was optional, and each product defined it), `0177` (a spatial
  object's association needed no `arcrole`) and `0185` (4.0.0 names no root
  element, and data of that age has `DataSet`).
- **Relaxed on the older form:** `0179` accepts a missing header, checks only
  the 4.0.0 fields and accepts a two-letter language. `0181` compares CRSs, not
  strings. `0184` isn't run: 4.0.0 asks for the OGC URI convention, but the
  official S-122 and S-421 samples write `EPSG:4326`.
- **JCOMM S-411** isn't an S-100 GML profile, so only the coordinate checks
  `0182` and `0183` run.

Other decisions:

- `0164` (conformance to the application schema) isn't implemented: it needs the
  products' XML schemas, which aren't bundled.
- `0165` also accepts `none` and `loxodromic`, which S-100 Part 7 permits.
- `0172` reports a reference that isn't `#` plus an id, and `0178` one whose
  object isn't in the dataset, so each fault is reported once. Real S-124 data
  fails `0178` when `theWarning` names the cancelled warning: the catalogue
  binds that role to the dataset's own preamble.
- `0167` and `0178` skip update datasets, whose references may point into the
  base dataset.
- `0176` runs only when the feature catalogue describes the major edition the
  dataset declares. It doesn't check the roles of spatial objects, which no
  type binds.
- `0183` reads positions in the order the reader does. A dataset with swapped
  axes is one `{product}-PROJ-AXIS` finding, not one for each position. It checks
  only geographic CRSs.
- `0184` accepts `https`, as well as `http`.
- S-412's own rules are all warnings while it's a draft. The generic ones keep
  their S-158:100 class, because they're about the S-100 encoding.

## 5. Test data

- **S-58:** the 34 IHO test cells with their expected-result reports. They
  are IHO material, so tests download them into a cache. Each test uses
  `Assert.SkipUnless` when the data is missing, and asserts that the check
  the index names for the cell fires on it. Synthetic fixtures built with
  `S57DocumentWriter` cover the classes the IHO cells don't.
- **S-158:101:** there are no official check-by-check test cells. Use
  synthetic S-101 fixtures from `S101DocumentWriter`, the S-164 v2.0.0
  exchange sets and the IHO S-101 test datasets as smoke tests (no Critical
  findings expected on conformant data), and the NOAA round trip from
  epic #1210.
- **Converter output:** the S-101 → S-57 round-trip harness gains a
  "no unexpected S-58 Critical or Error" assertion.

## 6. Slices

| # | Slice | Size |
|---|---|---|
| 0 | `Critical` severity, IHO check reference on rules, catalogue generators for S-58 and S-158:101, `--list-checks` coverage report. Rewrite the missing validation design note into this one. | S |
| 1 | S-58 Check 2000 (table), and §3.2 `DSID`/`DSPM`/`M_COVR` checks replacing `S57-R-1.x`. Annex C `ExpectedBy` marking on converter output. | M |
| 2 | S-58 §3.1 structure and topology Critical checks (about 63), folding in `S57TopologyCheck`. IHO test cells wired in. | M |
| 3 | S-58 Critical checks in §3.2 and §3.4 (about 80), with the spatial predicate helpers. Stop relabelling `S101-as-S57/`. | L |
| 4 | S-158:101: rekey existing rules, then the 71 Critical Errors and linked tables. | L |
| 5 | S-58 and S-158:101 Errors, then Warnings, in batches by section. | XL, ongoing |
| 6 | Exchange-set and update checks (S-58 §3.3, S-158:101 exchange-set checks); inter-dataset checks. | M |
| — | S-158:401 pack when it leaves draft; S-158:100 layer when its list is found. | — |

Slices 1–3 deliver the most value: they cover the S-57 our converters write
and the cells users bring. Slice 4 matters once S-101 production data is
common.

## 7. Alternatives rejected

- **Keep validating S-57 through S-101.** It's cheap, but it can't detect
  S-57 encoding faults that translation repairs or drops, and its findings
  carry S-101 ids that no S-57 producer recognises.
- **Call an external validator.** The S-58 validators that HOs use (for
  example dKart Inspector or ArcGIS Maritime) are commercial and
  Windows-only. They can't run in CI on Linux or inside SoundCharts.
- **Interpret the S-58 / S-158 check syntax directly.** The syntax is
  semi-formal prose ("For each … WITHIN …") with free-text conditions. A
  general parser would be fragile. Predicate helpers plus generated
  metadata keep each check readable and testable.

## 8. Decisions

- **S-58 edition (2026-11-30).** Target Ed 8.0.0, the edition in force. The
  result of the Ed 9.0.0 vote (CL 43/2026, closed 2 October 2026) and its
  text weren't available. S-158:101 1.1.0 already cites 9.0.0 ids.
  Regenerating for 9.0.0 is #1837.
- **S-158:100 scope (2026-11-30).** The Ed 1.0.0 list is in
  `iho-ohi/S-100-Validation-Checks`. This epic implements only the subset
  S-158:101 §5 applies to S-101 (#1838, #1840). The rest is #1839. Its Part
  10c checks (#2191) are `S158Part100Hdf5Rules`, which run on the HDF5 file
  and not on the parsed dataset: the readers accept files the checks reject,
  so a model has already lost what most of them look at. Each product gives
  an `Hdf5ProductProfile` of its tables. A file that declares an older edition
  gets only the checks that hold for every edition.
- **IHO text (2026-11-30).** Generated catalogues carry facts only (§4.2).
  The maintainer is asking the IHO for a permission number; #1841 adds the
  messages back if it's granted.
- **Critical findings in SoundCharts (2026-11-30).** Badge only. The cell
  loads as normal. The dataset row and validation pane show a Critical
  count, and the overlay draws Critical findings apart from Errors. There's
  no dialog and no blocking: SoundCharts isn't an ECDIS, and it's used to
  inspect broken cells, including converter output.
  Since 2026-12-06 the dataset row shows the Error count when nothing is
  Critical ([Validation findings](validation-findings-ux.md) D3).
