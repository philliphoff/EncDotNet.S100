# S-98 Edition 3.0.0 and S-164 Edition 2.0.0 review

> Status: **Assessment** ([#2091](https://github.com/philliphoff/EncDotNet.S100/issues/2091),
> part of [#2075](https://github.com/philliphoff/EncDotNet.S100/issues/2075)).
> No production code changes. This note compares the October 2026 S-98 and
> the November 2026 S-164 with what the library, SoundCharts and `s100` do
> today, and lists the work that follows. It doesn't replace
> [S-98 interoperability](s98-interoperability.md) or
> [S-164 conformance](s164-conformance.md); those notes stay the source of
> truth for the rule engine and the test matrix.

## 1. Problem

The interoperability code and its two design notes were written against
S-98 Edition 2.0.0 (October 2025) and the S-164 2.0.1 draft (July 2026).
The IHO has since published:

- **S-98 Edition 3.0.0** (October 2026), *S-100 ECDIS and Interoperability
  Specification*, with a new **Annex A: S-100 ECDIS Data Constraints**
  (Edition 3.0.0). The 2.0.0 Annex A (Interoperability), Part A and Part B
  are withdrawn.
- **S-164 Edition 2.0.0** (November 2026), the instruction manual for the
  IHO test datasets for S-100 ECDIS, with normative references to S-100 5.2
  and S-98 Edition 3.0.

The same epic moves S-122, S-123, S-127 and S-131 to Edition 2.0.0, and
S-98 3.0.0 now lists all four as products an ECDIS must handle. So the
question is what in our display planes, inter-product suppression, display
combinations and conformance matrix is now out of date, wrong, or missing.

Three things make this more than an edition bump:

1. **The Interoperability Catalogue (IC) framework is gone.** Dozens of code comments and
   `SpecCitation` strings, in more than 20 source files, cite S-98 2.0.0 Annex A, Part A or
   Part B (for example "Annex A §8.4.1 + Part B §B-3.1.2" on
   `S98SuppressionPolicy`, "Part A §A-6.9.1" on R-101-102-A/B). Those
   clauses no longer exist.
2. **The main document is renumbered.** From old §9 on, every clause moves
   down by one (§12.12 Navigational warnings is now §11.12), so code that
   cites "S-98 §12.12.1" points at the wrong clause in 3.0.0.
3. **Appendix D (enhanced safety contour and water level adjustment)
   tightens S-102 behaviour** that SoundCharts implements as its own
   portrayal: which S-101 features S-102 suppresses, the colour of the
   coverage border, the shape of the safety contour, and an Uncertainty
   selector.

## 2. Constraints

- SoundCharts isn't an ECDIS and won't be type-approved. As in
  [S-164 conformance §5](s164-conformance.md#5-deliberate-differences), a
  requirement that only makes sense on a bridge (alerts, type-approval
  records, monitoring mode) is noted, not adopted.
- Spec PDFs aren't committed. This note quotes clause numbers and short
  phrases only; the S-164 manual is IHO copyright and is described in our
  own words.
- Upstream catalogues stay byte-identical (CLAUDE.md, spec assets).
- S-98 3.0.0 Appendix D says it is "not currently integrated with the
  existing S-100 portrayal mechanisms" of S-100 5.2 Part 9. ESC and WLA stay
  host behaviour, as [gridded portrayal](https://github.com/philliphoff/EncDotNet.S100/blob/claude/gridded-portrayal-note-2090/docs/design/gridded-portrayal.md)
  §5.5 proposes.

## 3. Sources

| Source | Version | How obtained |
|---|---|---|
| S-98 Main | Edition 3.0.0, October 2026, 114 pp | iho.int standards page (page last modified 3 December 2026), direct PDF download |
| S-98 Annex A: S-100 ECDIS Data Constraints | Edition 3.0.0, October 2026, 18 pp | iho.int, direct PDF |
| S-98 2.0.0 set (Main, Annex A Interoperability, Part A, Part B) | Edition 2.0.0, October 2025 | iho.int ZIP, for the clause-by-clause comparison |
| S-164 instruction manual | Edition 2.0.0 (`S-164 Ed 2.0.0_FINAL.pdf`, 12 November 2026) | iho.int ZIP. Its cover still reads "Draft Edition 2.0.0 – November 2026"; every page footer reads "Edition 2.0.0". |
| S-164 test data bundled by the IHO | `AD_S164_v2.0.0_3June2026.zip` plus three S-124 ZIPs | Same iho.int ZIP |
| S-164 test data on GitHub | Release `v2.0.0` (16 October 2026, 39 exchange sets) | Already pinned in `tests/EncDotNet.S100.S164.Tests/s164-v2.0.0.json` |
| S-164 sub-group repository | `iho-ohi/S-164-Sub-Group`, head of 7 December 2026; latest tag `v2.0.0` | Cloned. `data/Catalogues` holds the PCs and FCs the tests use; `data/Staging` holds draft datasets. |

**Not reachable** (GitHub asked for credentials, so private or removed):
`iho-ohi/S-98-Product-Specification`, `iho-ohi/S-98-Interoperability`,
`iho-ohi/S-104-Product-Specification`, `iho-ohi/S-111-Product-Specification`
and `iho-ohi/S-102-Product-Specification-Development`.
`iho-ohi/S-98-Product-Specification-Development` is public but holds only the
2.0.0 sources, so there's no public change log for 3.0.0. The comparison
below is a sentence-level diff of the two PDFs' text, checked by hand.

## 4. What changed in S-98 Edition 3.0.0

### 4.1 Structure

- **The IC framework is removed.** 2.0.0 Main §8 (Interoperability), Annex
  A (interoperability levels 0–4 and the IC), Part A (Level 1, including
  §A-3.2.1.1 display planes and §A-6.9.1 S-102 over S-101) and Part B
  (Level 2, including §B-3.1.2 predefined combinations) have no successor.
  2.0.0 already said the IC was unpublished and not required. 3.0.0 also
  drops the IC paragraph from the introduction, the IC concept from dual
  fuel (old §19.1), and the sentence that drawing order "may be modified if
  interoperability is activated".
- **Annex A is now "S-100 ECDIS Data Constraints"**: producer-side rules
  with no new ECDIS requirements. §3 GML coverage in exchange catalogues, §4
  GML geometry (inline or by reference only), §5 ESC/WLA data, §6
  certificates, §7 support files, §8 gridded formats and projections, §9
  FC/PC compatibility, §10 dual fuel, §11 overlaps, §12 exchange set
  metadata, §13 scales, §14 HDF5 (S-102 and S-104 DCF 2 only; S-111 DCF 2 or
  3).
- **Renumbering.** Old §9 becomes §8 and so on to the end: old §12 → §11,
  §13 → §12, §15 → §14, §20 → §19, §21 → §20. The priority layers (old
  Main §9.2.1) are now **§8.2.1**, still informative and with the same list.

### 4.2 Changes that touch this repository

| Clause (3.0.0) | Change from 2.0.0 |
|---|---|
| §6.1.1 | Mandatory products now include **S-122, S-123, S-127 and S-131** (Edition 2.0.0 in the epic), alongside S-101/S-57, S-102 (ESC and WLA only), S-104 (WLA only), S-111, S-124, S-128 (update status reports and graphical index only) and S-129. The mariner must be able to switch "graphical display and processing" of S-111, S-122, S-123, S-124, S-127, S-129 and S-131 on and off. §6.1.3 future products shrink to S-125, S-411 and S-412. |
| §6.1.4 (new) | In Display Base and Standard Display, user selector settings are preserved, and S-101, S-102 and S-104 together develop the safety contour per Appendix D. |
| §7.1 item 9 | For the products in §6.1.1, the ECDIS must at least support **Lua** portrayal catalogues (Part 9a and Part 13). The text on IC filtering is removed. |
| §7.2.9 | Display planes split portrayal output into "lists" (2.0.0: "mutually exclusive lists"). |
| §8.2.1 | Priority layers renumbered from §9.2.1; content unchanged. |
| §11.2, §11.2.1 (new) | A non-ENC dataset's display range is **minimumDisplayScale to optimumDisplayScale** (2.0.0: to maximumDisplayScale). Without those values it is shown by default. Non-ENC datasets may overlap only when their scale ranges don't; otherwise the user picks the provider, or the largest or closest optimumDisplayScale wins. "There is no algorithm defined for the selection and rendering of non-ENC data." |
| §11.5.3 | Only "non official data" boundaries of other products must be selectable; the 2.0.0 requirement for no-data areas of gridded data is gone. |
| §11.7.2 | The indication text changes from "Display Not Real Time" to **"Display Not Current Time"**, and the selected date or range must at least be available on demand. |
| §11.9.10 | A selector named **"Uncertainty"** makes route checks take accuracy into account; it may be split into horizontal and vertical. Appendix D uses it for S-102 and S-104 uncertainty. |
| §11.10.1 | The legend adds units for depths and heights and shows the selected and the displayed safety contour separately. |
| §11.12.2 | NAVWARN classification "On chart" (default), "Off chart", "Information"; manual filter criteria (type, producer, series, topic, hazard dates, valid time) are a "must"; automatic filtering by time and distance from own ship or route is a "should", and a warning without spatial extent becomes Information under it. |
| §11.12.3, §11.12.4 (new) | A cancelled S-124 dataset, or one past its end date, may be deleted after three months; any S-124 dataset one year after its `publicationTime`, unless the user keeps it. |
| §12, §12.2 | Gridded data: S-102 `QualityOfBathymetryCoverage` (DCF 9) is an allowed exception; S-111 may be DCF 2 or 3. A discrimination interval applies around a time step's start and end. |
| §14.1 (7) | The pick report returns "information about the visible features" (2.0.0: "only"). |
| §14.1 (10) | Features whose `featureReference.interoperabilityIdentifier` contains the picked feature's identifier must be merged into its pick report. |
| §19.1 | The FC must match a dataset's edition and revision. |
| App B, App C | Import error codes added (SSE 129, 134–138, fileless cancellation); update status reports cover S-102, S-104 and S-124 completeness. |
| App D intro | S-102 coverage border uses colour token **DEPWL** (dark blue; xyL given in a footnote for Day, Dusk and Night). Also in 2.0.0, but the clause it hangs from moved. |
| D-1.1 (new) | Sun illumination is optional; if provided it's selectable, **off in Base and Standard Display**, uses one sun azimuth and elevation for all data, and should be adjustable. |
| D-1.2 (new) | S-102 may drive ESC only if its producer is the ENC producer, or the ENC producer signed it, or a certificate from the ENC producer names the S-102 producer. |
| D-1.3 | ESC is limited to the exchange catalogue display scales (§11.2). An overlap larger than one cell shows "OVERLAP" and the user chooses the producer; overlaps within one dataset take the shoalest value. Nearest neighbour, rectangular grids only; ESC only where the S-101 sounding datum equals the S-102 vertical datum. |
| D-1.4 | ESC is **on by default**. S-102 suppresses S-101 **Depth Area, Dredged Area and Depth Contour**, and with them the S-101 safety contour, shallow pattern, accuracy portrayal, dredged-depth text and contour labels. The ESC is built from **common edges of the cells' rectangular extents** whose depths straddle the safety contour value (Figures D-4 to D-7), not from an interpolated isoline. The border follows data cells along the dataset edge and around interior fill. |
| D-1.5 (new) | With Uncertainty on, each S-102 depth is made shallower by its uncertainty (or by `maximumUncertainty` when cells carry none). |
| D-3.1 | S-102 substitutes S-101 depths except where `depthSubstitution = disableDepthSubstitution`; WLA still adjusts those. |
| D-3.3 | Vertical clearances are adjusted only where S-102 and S-104 overlap and WLA is on: clearance + `datumSeparationValue` − S-104 height (− S-104 uncertainty with Uncertainty on), using the largest intersecting S-104 value. |

Appendix E (rendering by drawing priority, then geometry type; masking by
DataCoverage scale) and Appendix G (S-111 thinning) are unchanged in
substance.

## 5. What changed in S-164 Edition 2.0.0

- **The test list is the 2.0.1 draft's.** Every test name in the published
  manual matches a row of the [S-164 conformance matrix](s164-conformance.md#7-matrix),
  which used the draft. The manual is one document rather than the draft's
  Parts 1–9, so the matrix keeps its part headings as grouping only.
- **References are mixed.** Most tests still cite S-98 2.0.0 numbering
  (FixedDateRange "S-98 12.8.1", SafetyContour "S-98 12.10.9", catalogue
  tests "S-98: 20.1 and B-1"); the NAVWARN tests use 3.0.0 numbering
  ("S-98 11.12.1"); "ENC encoding" cites the new "S-98 DC Annex". The matrix
  keeps the manual's references as printed.
- **Still draft in places.** The non-ENC tests carry TODOs: S-102 should
  check producer permission (D-1.2) and display only within the catalogue
  scale range; S-122 "and others" should display only within the MSVS
  range; S-131 notes that its 2.0.0 portrayal changed. Several result
  blocks read "tbd" and positions read "XXX.XXX".
- **Non-ENC tests.** One test each for S-102, S-111, S-122, S-124 (two),
  S-127, S-129 and S-131 under "Loading and update of non-ENC S-100
  datasets", plus the WLA group (WaterLevelAdjustment,
  AdjustmentOfDepthValues, WLAFeatureInformation, UncertaintyWLA,
  WLATimePeriod, IncompatibleDatums, WLAPlanning1). The S-102 test checks
  the coverage border; the S-104 test checks adjusted and unadjusted
  soundings in the pick report, an uncertainty-adjusted sounding with
  Uncertainty on, and the "Overlap" prompt (exchange set WLAOverlap).
  The S-122, S-127, S-129 and S-131 tests all load exchange set Overlays and
  check display on/off and pick details.
- **S-123 has no test.** The manual has no S-123 section, neither data set
  has an S-123 exchange set, and `data/Catalogues` has no S-123 FC or PC.
  The sub-group repository stages two S-123 2.0 GML files
  (`data/Staging/S-123/12300AA_164_123_JS.GML` and a lon-lat variant), so a
  test is likely in a later release. Nothing in S-164 2.0.0 needs S-123;
  #2089 can use the staged files as fixtures.
- **Two data sets, both labelled v2.0.0.** The IHO ZIP (June 2026) and the
  GitHub release (October 2026) overlap but differ:

  | Only in the IHO ZIP | Only in the GitHub release (pinned) |
  |---|---|
  | Chart1Dev, CorruptData, CorruptFeatureCatalogue, DisplayPriorities1, InvalidObjects, InvalidSequence004–005, Overlap, Part15 (InvalidPermitFile), **PolarData**, ScaleMinimum | Chart1, DisplayOther_FC210, EnhancedSafetyContour, MultipleRevisions, OutOfCatalogueSequenceDataset, OverlayS129, Overlays, S102, S111, UpdateInformation, WaterLevelAdjustment, WLAOverlap |

  (S124MsgMGMT, S124NAVWARNSelection and Safetycontour in the IHO ZIP match
  S124MessageManagement, S124NAVARNSelection and SafetyContour in the
  release.) The S-164 conformance note says there's no polar data yet; the
  IHO ZIP now has `PolarData` (three S-101 cells), plus data for
  DisplayPriorities1, ScaleMinimum and the Overlap test. Still absent from
  both: Reissue, PreReissue, ReissueUpdate, DataManagement*, the dual-fuel
  sets, LanguagePacks, InvalidFeatures, the catalogue-signature sets,
  MissingRevisionInformation and WLAInvalid.
- **Catalogues the tests use.** In `data/Catalogues/PortrayalCatalogues`,
  S-122 2.0.0, S-127 2.0.0, S-128 2.0.0 and S-131 2.0.0 are **Lua** PCs;
  S-111 2.0.0, S-124 2.0.0 and S-129 2.0.0 are still XSLT; S-102 3.0.0 is
  Lua. The S-102 and S-111 PCs match ours byte for byte apart from line
  endings. There's no S-104 PC.

## 6. Gap table

Status uses the [S-164 conformance key](s164-conformance.md#2-status-key):
Supported, Partial, Gap, N/A, plus **Re-cite** for code that is right but
cites a clause that has moved or gone, and **Not reviewed** or **Not run**
where this review didn't check the code or no test runs the data.

### 6.1 Display planes, suppression and display combinations

| Requirement | Clause | Status | Evidence | Note |
|---|---|---|---|---|
| Plane enum and its spec basis | S-98 3.0.0 §7.2.9, §8.2.1 (informative) | Re-cite | `src/EncDotNet.S100.Core/Interoperability/S98DisplayPlane.cs` | The ordering stands. Its remarks cite Main §9.2.1 (now §8.2.1), Annex A §8.4.1 and Part A §A-3.2.1.1 (withdrawn). Rewrite as SoundCharts' derivation from §8.2.1 and MSC.530(106)/Rev.1. |
| Default planes for S-122, S-123, S-127, S-131 | §6.1.1, §11.2 | Supported (S-123: Gap) | `src/EncDotNet.S100.Datasets.Pipelines/Registry/S100Products.cs` | S-98 3.0.0 assigns no plane per product and defines no rendering algorithm for non-ENC data (§11.2), so the derived planes stay. S-123 has no registration (#2089). The registry's comments call them "out-of-S-98-scope products", which is no longer true. |
| Rule citations R-101-102-A/B, R-102-102-A, R-101-124-A, R-104-A, R-101-104-B, R-111-A, and the `WX` rules | Withdrawn Annex A §8.4.1, Part A §A-6.9.1, Part B §B-3.1.2; now App D-1.4, §8.2.1 | Re-cite | `src/EncDotNet.S100.Core/DatasetPipelines/Interoperability/S98DefaultRules.cs` | R-101-102-B is now backed by App D-1.4. The others become SoundCharts rules "by analogy" with §8.2.1, like the `WX` rules already are. |
| Features S-102 suppresses | App D-1.4 | Partial | `src/EncDotNet.S100.Core/DatasetPipelines/Interoperability/S98SuppressionPolicy.cs` | Suppresses DepthArea and DepthContour. **DredgedArea** isn't suppressed. The MSC.232(82) exception keeps the S-101 safety contour inside S-102 coverage; D-1.4 now suppresses it there, because the ESC replaces it. |
| ESC on by default; user selects S-102 as the depth source | App D-1.4 | Supported | `src/EncDotNet.S100.Datasets.Pipelines/S102DatasetProcessor.cs` | Loading S-102 activates it; display combinations deactivate it with `SetActive`. |
| ESC geometry from cell-extent edges | App D-1.4, Figures D-4 to D-7 | Gap | `src/EncDotNet.S100.Datasets.Pipelines/Portrayal/S102DepthLines.cs` | Traced with marching squares through sampled nodes, so the contour cuts across cells. D-1.4 wants a stepped line along cell edges, and no edges along the dataset boundary or between data and fill. |
| S-102 coverage border colour | App D-1, D-2 | Gap | `src/EncDotNet.S100.Datasets.S102/S102PortrayalCatalogue.cs` | Dashed `CHGRD`. App D asks for `DEPWL`, which isn't in the S-102 PC colour profile; it would need its xyL values from the footnote in our own palette. The S-164 S-102 test checks for a blue border. |
| S-102 border shape | App D-1.4, Figure D-6 | Partial | `src/EncDotNet.S100.Datasets.Pipelines/Portrayal/S102DepthLines.cs` | Traced as the 0.5 isoline of a valid-data mask (halfway between nodes), not along cell edges. |
| Sun illumination | App D-1.1 | Partial | `src/EncDotNet.S100.Datasets.Pipelines/Portrayal/S102Relief.cs`, `src/EncDotNet.S100.Core/Pipelines/Coverage/ReliefShading.cs` | Off by default and selectable. Not forced off in Base or Standard Display; azimuth fixed at 315° with no mariner control. |
| Producer permission for ESC | App D-1.2 | Gap | — | Any S-102 drives suppression and ESC. Needs the Part 15 producer identity (`s100-data-protection`). |
| ESC limited to catalogue scales; overlap indication | App D-1.3 | Gap | — | No "OVERLAP" indication or producer choice; overlapping S-102 is drawn by stack order. |
| Base or Standard Display keeps S-102 and S-104 for the safety contour | §6.1.4 | Supported | `src/EncDotNet.S100.Viewer/Services/DisplayCombinations/` | Display category changes S-101 viewing groups only; S-102 processing doesn't read it. |
| Predefined display combinations from an IC | Withdrawn Part B §B-3.1.2 | N/A | `src/EncDotNet.S100.Viewer/Services/DisplayCombinations/` | Nothing in S-98 3.0.0 defines combinations. The built-in combinations stay a SoundCharts feature; the planned IC loader (`TODO PR-L2-RESYNC`, `S100_IC_PredefinedCombination`) has nothing to load. |
| Switch display and processing per product | §6.1.1 | Partial | `src/EncDotNet.S100.Viewer/Services/DisplayCombinations/DisplayCombinationService.cs` | Per-dataset visibility and `SetActive` exist. "Processing" includes pick and update status reports; a hidden dataset still answers route checks on purpose (S-164 conformance §5). |

### 6.2 Non-ENC display, time, pick and warnings

| Requirement | Clause | Status | Evidence | Note |
|---|---|---|---|---|
| Lua PCs for §6.1.1 products | §7.1 item 9 | Partial | `src/EncDotNet.S100.Specifications/content/` | Lua: S-101, S-102, S-127, S-131. Bundled S-122 is XSLT while its 2.0.0 PC is Lua (#2084); S-127 bundles its final 2.0.0 Lua PC (#2085). S-128's 2.0.0 PC is Lua; we bundle an outline adapter. S-111, S-124 and S-129 have only XSLT PCs upstream, so §7.1 can't be met for them by anyone yet. |
| Non-ENC scale range minimum to optimum | §11.2 | Partial | `src/EncDotNet.S100.Renderers.Mapsui/MapsuiDatasetLayerSession.cs` | The catalogue `minimumDisplayScale` hides a dataset when zoomed out (unless Ignore scale minimum is on). No upper limit at optimumDisplayScale, and `ExchangeSetService` passes `maximumDisplayScale`, the 2.0.0 bound. |
| Non-ENC overlap resolution | §11.2.1 | Gap | — | Overlapping non-ENC datasets all draw. |
| "Non official data" boundaries | §11.5.3 | Partial | `src/EncDotNet.S100.Viewer/ViewModels/DatasetsViewModel.cs` | `notForNavigation` is carried per dataset; no selectable boundary for other products. |
| "Display Not Current Time" | §11.7.2 | Gap | `src/EncDotNet.S100.Viewer/Resources/Strings.resx` (`TimelinePanel_DisplayNotRealTime`) | Text is "Display Not Real Time". The date is shown on demand in the Timeline. S-164 FixedDateRange still cites old §12.8.1. |
| Uncertainty selector | §11.9.10, App D-1.5, D-3.3 | Gap | `docs/design/chart-wide-water-level-adjustment.md` §3.3 | Combined S-102 and S-104 uncertainty is shown in the depth card, but nothing named "Uncertainty" moves depths or the safety contour. That note's "S-98 doesn't ask for that" is no longer true. |
| Legend units; selected vs displayed safety contour | §11.10.1 | Not reviewed | — | The legend wasn't compared against the new list in this review. |
| NAVWARN classification | §11.12.2 | Supported | `src/EncDotNet.S100.Viewer/Services/NavigationalWarningClassificationStore.cs` | On chart (default), Off chart, Information. Comments cite §12.12.x. |
| NAVWARN manual and automatic filters | §11.12.2 | Partial | `src/EncDotNet.S100.Viewer/ViewModels/NavigationalWarningsViewModel.cs`, `src/EncDotNet.S100.Viewer/Services/NavigationalWarningProximity.cs` | Time, scope and distance filters exist for the list and the NEW indication. No producer or series filter, and warnings without geometry aren't classed as Information when the distance filter is on. |
| NAVWARN deletion after three months or one year | §11.12.3, §11.12.4 | Gap | — | Both are "may". Nothing ages out; retention is the Library's. Low priority. |
| Pick merge by `interoperabilityIdentifier` | §14.1 (10) | Gap | `src/EncDotNet.S100.Viewer/Services/PickService.cs` | The identifier is read for S-122 and S-124 but pick doesn't merge on it. |
| Pick returns visible features | §14.1 (7) | Supported | `src/EncDotNet.S100.Viewer/Services/PickService.cs` | Pick works from drawn hits. |
| Depth substitution opt-out | App D-3.1 | Gap (blocked) | — | `depthSubstitution` isn't in the bundled S-101 FC 2.0.0 or 2.1.0, so no data can carry it yet. |
| Vertical clearance adjustment | App D-3.3 | Partial | `src/EncDotNet.S100.Datasets.S101/S101VerticalClearances.cs`, `src/EncDotNet.S100.Navigation/ClearanceDatum.cs` | `datumSeparationValue` is read for route checks. The D-3.3 formula, the S-102 ∩ S-104 restriction and the largest-value rule weren't checked against the code here. |
| Gridded formats | §12, Annex A §14 | Supported | Product READMEs | S-102 DCF 2 (9 for quality not read), S-104 DCF 1, 2 and 8, S-111 DCF 1, 2, 3 and 8 are read. Reading more than the ECDIS minimum is fine. |
| GML geometry inline or by reference | Annex A §4 | Supported | #2071, #2078 | Geometry by `xlink:href` resolves in every GML reader. |
| FC edition and revision match | §19.1 | Partial | `src/EncDotNet.S100.Core/DatasetPipelines/IDatasetProcessor.cs` | Mismatch is a warning badge (S-164 conformance, OutOfCatalogueSequence). |

### 6.3 S-164 Edition 2.0.0

| Test or data | S-164 reference | Status | Note |
|---|---|---|---|
| Test names | Whole manual | Supported | Matrix names match; no rows to add or remove. |
| PolarData1, PolarData2, HighLatitudeScaleBar | S-98 12.10.1 (old numbering) | Gap (data now exists) | `PolarData` is in the IHO ZIP only. Pinning it needs a second manifest entry with that ZIP's URL and hash. |
| DisplayPriorities1, ScaleMinimum, OverlappingData, InvalidSequence004–005, Corrupt* | Various | Not run | Data in the IHO ZIP only; same pinning question. |
| Marine Protected Areas, Marine Traffic Management, Marine Harbour Infrastructure | S-98 6.1.1 | Supported (S-122 PC edition Partial) | Exchange set Overlays. Our S-122 PC is the XSLT one; the tests' is the 2.0.0 Lua PC (#2084). S-127 bundles the 2.0.0 Lua PC (#2085). The S-131 test notes the 2.0.0 portrayal changed (#2077). |
| S-102 | S-98 6.1, 13 (old numbering) | Partial | Coverage border colour and ESC shape (§6.1 above). TODO items for D-1.2 and scale ranges. |
| WaterLevelAdjustment, UncertaintyWLA, WLAOverlap | S-98 Appendix D-2 | Partial | Needs the Uncertainty selector and an overlap prompt. Tracked by the WLA design note. |
| S-123 | — | N/A | No test, data or catalogue in S-164 2.0.0. |

## 7. Decisions

1. **Treat the IC as withdrawn.** Drop the IC loader from plans. Keep
   `S98DefaultRules` and the built-in display combinations as SoundCharts
   behaviour, and say so in their docs instead of citing Annex A, Part A or
   Part B. Keep the 2.0.0 citations only where we still follow a 2.0.0 rule
   on purpose, marked with the edition.
2. **Cite S-98 3.0.0 by default**, with the edition in the citation ("S-98
   Ed 3.0.0 §11.12.2"), so the next renumbering is searchable.
3. **Follow App D-1.4 for S-102 suppression**, including Dredged Area and the
   S-101 safety contour inside S-102 coverage, once the ESC follows cell
   edges. Doing the suppression first would leave a coarser safety contour
   than today's.
4. **Keep our own planes for the Phase 2 products.** S-98 3.0.0 brings them
   into scope but gives no plane or algorithm for them (§11.2).
5. **Keep the matrix's S-164 references as printed**, even where they use
   old numbering, so rows can be matched with the manual.

## 8. Alternatives considered

- **Rewrite the S-98 interoperability note for 3.0.0.** Rejected: most of it
  records why the engine was built as it was against 2.0.0, which is still
  true. It gets an edition pointer to this note instead.
- **Keep citing 2.0.0 everywhere.** Rejected: §6.1.1 and Appendix D now
  carry requirements that apply to us, and contributors need one current
  edition to read.
- **Bundle `DEPWL` by editing the S-102 colour profile.** Rejected: upstream
  catalogues stay byte-identical. The border is host portrayal, so its colour
  belongs in host code with the App D xyL values.

## 9. Work items

No issues have been filed for these; #2075 and the issues named are the
existing homes where one fits.

1. **Re-anchor S-98 citations.** Replace Annex A, Part A and Part B citations
   and renumbered Main clauses across `src/` (`S98DisplayPlane`,
   `S98DefaultRules`, `S98SuppressionPolicy`, `S100Products`, NAVWARN and
   date-dependent services), the `s100-interoperability` skill and the
   READMEs. Comments only; no behaviour change.
2. **S-102 suppression per App D-1.4.** Add DredgedArea; suppress the S-101
   safety contour, shallow pattern, accuracy portrayal, dredged-depth text and
   contour labels inside S-102 coverage. Update `S98SuppressionPolicy`, its
   tests and the visual baselines. Depends on item 3.
3. **ESC from cell edges.** Replace marching squares in `S102DepthLines`
   with the D-1.4 edge selection, and trace the border along data cells
   (Figure D-6). Covers S-164 S-102 and UserSelectedSafetyContour.
4. **`DEPWL` coverage border** for S-102 and the WLA area, in host colours
   from the App D xyL values, replacing dashed `CHGRD`.
5. **Uncertainty selector.** One mariner setting named "Uncertainty"
   (optionally horizontal and vertical) that applies D-1.5 to S-102 depths
   and D-3.3 to S-104 values, feeds the ESC and route checks, and is shown in
   the legend. Update the WLA note §3.3.
6. **"Display Not Current Time"** in `Strings.resx` and the tests and docs
   that quote it.
7. **Non-ENC scale range.** Pass and apply optimumDisplayScale as the upper
   bound for non-ENC products (§11.2), and resolve non-ENC overlaps
   (§11.2.1).
8. **ESC data constraints.** S-102 overlap indication and producer choice
   (D-1.3); producer permission (D-1.2) once Part 15 producer identity is
   available to the pipeline.
9. **Sun illumination rules.** Turn relief off in Base and Standard Display
   and expose azimuth and elevation (D-1.1).
10. **Pick merge** on `featureReference.interoperabilityIdentifier` (§14.1
    item 10).
11. **NAVWARN filters.** Producer and series filters; class geometry-less
    warnings as Information under the distance filter (§11.12.2).
12. **S-164 data from the IHO ZIP.** Decide whether to pin
    `AD_S164_v2.0.0_3June2026.zip` alongside the GitHub release, to run
    PolarData, DisplayPriorities1, ScaleMinimum and Overlap.
13. **Phase 2 catalogues.** Lua PCs for S-122 and S-127 (#2084, #2085),
    S-131 2.0.0 (#2077), S-123 (#2089, fixtures from the sub-group's staging
    folder), and the S-128 2.0.0 Lua PC (no issue yet).
14. **Vertical clearance check.** Compare the D-3.3 formula and its S-102 ∩
    S-104 restriction with the clearance code and the WLA note.
