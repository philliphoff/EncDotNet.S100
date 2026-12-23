# S-158:98 interoperability checks

> Status: **Accepted** (2026-12-22), implemented in the libraries and in
> `s100 validate`, but not yet in SoundCharts. For
> [#2194](https://github.com/philliphoff/EncDotNet.S100/issues/2194), part of
> [#1839](https://github.com/philliphoff/EncDotNet.S100/issues/1839). 17 of the
> 18 checks run: 12 in `S158Part98Rules` (`Datasets.Pipelines`) and five in
> `S158Part98ExchangeSetRules` (`ExchangeSets`). [Section 9](#9-decisions)
> records the decisions, [section 10](#10-slices) what is done and
> [section 11](#11-what-changed-in-the-implementation) what the design got wrong.

S-158:98 is the IHO's list of checks on S-100 datasets used together, such as
an S-102 surface whose vertical datum differs from the sounding datum of the
ENC under it. Every other rule pack checks one dataset. This note says what
each S-158:98 check needs, where a check over several datasets runs, and how
its findings name the datasets.

**Recommendation.** Add a rule set whose model is a *set of datasets*, in
`EncDotNet.S100.Datasets.Pipelines`. Run it from `s100 validate`, on an exchange
set or on several files, and later on demand in SoundCharts. Give
`ValidationFinding` a list of related datasets next to its `DatasetId`. Put the
five checks that read only the catalogue, support files or certificates in the
exchange-set rules of
[#2193](https://github.com/philliphoff/EncDotNet.S100/issues/2193) instead.

## 1. The check list

The source is S-158:98 Ed 1.0.0 (February 2025), from
[S-100-Validation-Checks](https://github.com/iho-ohi/S-100-Validation-Checks)
`Documents/S-158-98/1.0.0/`. It has 18 live checks: 4 Critical, 7 Error and 7
Warning. [`tools/s158-98-checks`](https://github.com/philliphoff/EncDotNet.S100/tree/main/tools/s158-98-checks)
generates the catalogue as facts only, as for the
[ENC checks](enc-validation-checks.md#42-the-check-catalogue-as-generated-data).

Two things about the source affect the design:

- **Its clause numbers are old.** The checks cite S-98 Annex C Ed 1.8.0.
  S-98 is now at Edition 3.0.0, which renumbers most of them
  ([edition review](s98-s164-edition-review.md)). Findings cite the check id
  and the clause as the check list gives it.
- **A 2.0.0 draft changes the answers.** The December 2026 working draft
  makes `98_3001`, `98_3002` and `98_3003` Warnings and limits `98_3001` and
  `98_3002` to datasets in the same scale range. It deletes `98_2001`,
  `98_4001` and `98_5001`. It adds an S-102 against S-104 datum check
  (`98_7008`), and about 15 checks on GML encoding, scales and certificates. We
  target 1.0.0, but shouldn't spend much on a check that the draft deletes.

## 2. What each check needs

In the **Data** column, *Yes* means that our readers already give the check
everything it needs, as of the proposal ([Reader gaps](#reader-gaps) says what
has been added since). The **Set** column says which rule set would hold it:
*D* for the dataset set in this note, *X* for the exchange-set rules of #2193.

| Check | Class | What it compares, in our words | Products | Data | Set |
|---|---|---|---|---|---|
| `98_1001` | Warning | Horizontal reference systems of datasets that overlap | All | Partly: S-102, S-104 and S-111 have `HorizontalCRS`, and S-101 is always WGS 84. The GML readers don't keep `srsName`. | D |
| `98_2001` | Warning | `dataDynamicity` is one of the predictions suited to water level adjustment (2, 3 or 5) | S-104 | Yes, but from the first `WaterLevel.NN` instance only | D |
| `98_3001` | Critical | Grids of one product that overlap by more than a cell of the coarser grid, for overlapping times | S-102, S-104, S-111 | Yes. Display scales come only from the catalogue ([section 5.3](#53-scale)). | D |
| `98_3002` | Error | Coverages in `CATALOG.XML` or S-128 that overlap in area and time | All | No: `DatasetDiscoveryMetadata` lacks `temporalExtent`, and `DataCoverage` lacks `optimumDisplayScale` | X |
| `98_3003` | Critical | Vector datasets that overlap by more than their specification allows, or 5 m | S-101 (see [section 5.4](#54-s-124-and-s-129-may-overlap)) | Yes: `DataCoverage` areas and scales | D |
| `98_3004` | Error | Features in one dataset with different vertical datums that overlap by more than a cell | S-102, S-104 | No: needs the per-instance datum and extent | D |
| `98_4001` | Warning | The grid's extent crosses the antimeridian or goes past a pole | S-104, S-111 | Yes. `S104-R-4.2` tests the S-104 grid points, not the cell edges. S-111 has no such rule. | D |
| `98_5001` | Error | A support file reference that leads into another product's or edition's files | All | Yes for references in the catalogue (`SupportedResources`, `RelativePath`). References inside datasets are read for S-101 only. | X |
| `98_5002` | Error | A dataset support file that isn't plain text, JPEG 2000 or TIFF 6.0 | Not stated | Yes: `SupportFileDiscoveryMetadata.DataType` and the file | X |
| `98_6001` | Error | The data server certificate's common name has the producer code | All | Yes: `CertificateEntry.Value` holds the X.509 certificate | X |
| `98_6002` | Error | The same certificate's state or province field has the data server role | All | Yes, as above | X |
| `98_7001` | Critical | The single vertical datum of an S-102 or S-104 dataset against the sounding datum of each ENC under it | S-101, S-102, S-104 | Yes: root `VerticalDatum` and the `SoundingDatum` areas (`SoundingDatumResolver`) | D |
| `98_7002` | Critical | The same for a dataset with several datums, one feature instance at a time | S-101, S-102, S-104 | No: needs the per-instance datum and extent | D |
| `98_7003` | Warning | S-102 cells with a depth inside an ENC skin-of-the-earth area other than Depth Area or Dredged Area | S-101, S-102 | Yes | D |
| `98_7004` | Warning | S-102 depths shoaler than the ENC's depth ranges, soundings and `valueOfSounding` | S-101, S-102 | Yes | D |
| `98_7005` | Warning | S-111 speeds above the `speedMaximum` of the ENC's tidal stream features | S-101, S-111 | Yes | D |
| `98_7006` | Warning | The depth of an S-111 current against the charted depth and water level | S-101, S-111 | The check can't be tested as written ([section 7](#7-checks-that-need-interpretation)) | — |
| `98_7007` | Error | Fill cells that aren't over the ENC's Land Area or Unsurveyed Area | S-101, S-102, S-104 | Yes for one datum. With several, it needs the per-instance extent. | D |

### Reader gaps

These gaps blocked `98_3002`, `98_3004` and `98_7002`, and part of `98_7007`.
The first two are closed:

1. **Per-instance vertical datum and `domainExtent.polygon`.** S-102 Ed 3.0.0
   §10.2.5 and S-104 Ed 2.0.0 §7.8 let a feature instance override the root
   `verticalDatum`, and bound the instance with `domainExtent.polygon`. The S-102
   and S-104 readers read the root value only. They now read both
   (`GetVerticalDatum` and `DomainExtent`). This also changed water level
   adjustment: see [section 11](#11-what-changed-in-the-implementation).
2. **Catalogue `temporalExtent` and `optimumDisplayScale`** (S-100 Part 17).
   `ExchangeCatalogueReader` ignored both and now reads them.
3. **Times of gridded S-104 and S-111 in the dataset catalog.**
   `LoadedDatasetProjector` sets `LoadedDataset.TimeRange` to `null` for them,
   although each coverage has a `TimePoint`. The rules can read the coverages, so
   this one blocks nothing.

The S-164 v2.0.0 sets for S-102, S-111 and water level adjustment have no
`domainExtent.polygon` and no `temporalExtent`. Fixtures for both gaps have to
be synthetic.

## 3. Where the checks run

### 3.1 The model

We compared four designs:

| | A. A rule set over a set of datasets | B. Per-dataset rules that find siblings through `ValidationContext.Services` | C. A rule interface for pairs | D. The S-98 rule engine |
|---|---|---|---|---|
| Fits `IValidationRule<TModel>` | Yes: the set is the model | Yes | No: a second interface, runner and coverage count | No: its rules return layers |
| Can see S-101 and S-102 types together | Yes, in `Datasets.Pipelines` | No: `Datasets.S102` doesn't reference `Datasets.S101` | Yes | No: it sees drawing instructions and grids |
| Reports a pair once | Yes | Needs a rule about which side reports it | Yes | — |
| Largest-scale ENC at a place (`98_7003`, `98_7007`) | Yes: the rule sees every cell | Yes | No: the answer depends on a third dataset | No |
| Effect on `IDatasetProcessor.Validate()` | None | Its cached report goes stale when a neighbour opens or closes | None | None |

**Use A.** B is what the [ENC checks note](enc-validation-checks.md) suggested, and what `S101DatasetFiles` does
for the base cell, updates and catalogue of *one* dataset. It works there because
those files belong to the dataset. A neighbouring dataset doesn't: it comes and
goes, and the finding belongs to neither side alone. D is rejected because it
changes what is drawn, which these checks must not do
([section 8](#8-relation-to-the-s-98-display-rules)).

### 3.2 The input

The model is a new class in `Datasets.Pipelines`, next to the products it reads:

```csharp
public sealed class InteroperabilityDatasetSet
{
    public required IReadOnlyList<InteroperabilityDataset> Datasets { get; init; }
    public IReadOnlyList<UnreadInteroperabilityDataset> Unread { get; init; }    // encrypted, compressed or unreadable
}

public sealed class InteroperabilityDataset
{
    public required LoadedDataset Dataset { get; init; }          // id, spec, bounds, typed payload
    public DatasetDiscoveryMetadata? Metadata { get; init; }      // its CATALOG.XML entry, if any
}

public static class S158Part98Rules
{
    public static ValidationRuleSet<InteroperabilityDatasetSet> Default { get; }
    public static ValidationCatalogueCoverage CheckCoverage { get; }
}
```

`LoadedDataset` is the type that every host already builds: `FileDatasetCatalog`
in `s100`, and `ViewerDatasetCatalog` in SoundCharts, where route checks use it.
Building the set from it means that the checks need no new way to open files.
The set computes shared facts on first use: coverage polygons, grid data areas,
time ranges, scale ranks, and the pairs whose bounds meet. A rule asks for
"S-102 and S-101 pairs that overlap" and doesn't search for them.

The set holds every value of every grid, so a host builds it, runs the rules and
drops it. `InteroperabilityDatasetSet.ReadAsync` reads the set from an exchange
set.

### 3.3 The hosts

| Host | Behaviour | When |
|---|---|---|
| `s100 validate <exchange set>` | Runs D and X after the signature and S-101 checks, on the set's current datasets | First |
| `s100 validate <file> <file> …` | Accepts more than one dataset, as `s100 route check` does. Validates each one, then runs D on all of them. One path gives today's output. | First |
| `s100 validate --list-checks` | Adds one S-158:98 row. Its count is the union of D and X. | First |
| Library | `S158Part98Rules.Default.Run(set)` | First |
| SoundCharts | A command that checks all open datasets together. Results show in the **Validation** dock under its planned *All open datasets* scope ([D2](validation-findings-ux.md#place-and-scope)). | Later |

SoundCharts shouldn't run the checks each time a dataset loads. Cells load as the
map moves, so the set is rarely complete, and each load would repeat the most
expensive checks. The check covers every open dataset, whether it's visible or
active, as route checks do.

The five X checks read the model that #2193 builds for Parts 15 and 17. Putting
them there avoids a second exchange-set model, and lets them run on a set whose
datasets can't be opened.

### 3.4 Checks that couldn't run

A pair can lack what a check needs: an ENC with no `SoundingDatum`, or a grid in a
CRS we can't transform. Skipping it silently would make the report look clean.
Add `ValidationReport.NotChecked`: a list of rule id, reason and datasets. It
doesn't affect `IsValid` or the exit code. `s100 validate` prints it under the
findings. We rejected `Info` findings for this, because they make `IsValid`
false.

## 4. How a finding names more than one dataset

| Option | For | Against |
|---|---|---|
| Name the others in the message only | No API change | A program can't read them, and a host can't show the finding on both datasets |
| **`DatasetId` plus `RelatedDatasets`** | Existing rules and hosts keep working; each problem is counted once | One dataset has to be the subject |
| Replace `DatasetId` with a list | No dataset is favoured | Changes every rule and host, for 18 checks; `RelatedFeatureId` no longer says whose feature it is |
| One finding per dataset | Each dataset's report is complete | Counts double, and `--suppress` and grouping see two problems |

**Use `RelatedDatasets`**, a list of a small record, so that a feature in the other
dataset can be named too:

```csharp
/// <summary>Another dataset a finding is about, and the feature in it.</summary>
public sealed record ValidationDatasetReference(string DatasetId, string? FeatureId = null);

// On ValidationFinding; empty for every existing rule.
public IReadOnlyList<ValidationDatasetReference> RelatedDatasets { get; init; } = [];
```

The rules for filling it in:

- `DatasetId` and `RelatedFeatureId` name the **subject**: the dataset the
  finding asks someone to look at first.
    - For a grid against an ENC, the subject is the grid.
    - For two datasets of one product, it's the one with the later issue date,
      then the later id. The choice is stable whatever order the files are given
      in.
- `RelatedDatasets` names the others. The message names all of them, so that
  text output needs nothing else.
- A pair gets **one finding per check**, with `BoundingBox` around the area
  concerned. For checks on cells, the message gives the number of cells and the
  worst value. The S-164 S-102 tile has about 4 million cells, so a finding for
  each cell isn't usable.

`s100 validate` adds `relatedDatasets` to a finding in its JSON, and lists the
other files in the **File** column. SoundCharts shows the finding for each dataset
it names, and counts it once in totals.

## 5. How overlap is decided

### 5.1 Area

1. **Bounds.** Compare WGS 84 bounds first. Split a box that crosses the
   antimeridian.
2. **Coverage.** Bounds that meet aren't an overlap. Compare the areas that have
   data:

   | Product | Area with data |
   |---|---|
   | S-101 | `DataCoverage` polygons, less their holes |
   | S-102, S-104, S-111 grids | Cells with a value. Each point stands for the cell around it (`CellExtent`). With several datums, only cells in the instance's domain extent count. |
   | S-104 and S-111 stations, S-111 ungeorectified grids | The points. They can be inside another product's area, but have no area of their own, so `98_3001` skips them. |

3. **Size.** Edges that touch aren't an overlap, and each check has a tolerance:

   | Check | An overlap counts when |
   |---|---|
   | `98_3001`, `98_3004` | A 2 × 2 block of the coarser grid's points all lie where both grids have data. An overlap narrower than one cell can't pass this test. |
   | `98_3003` | Something is left after shrinking the shared area by 2.5 m on each side, in a local metric projection. That is a width of more than 5 m. |
   | `98_3002` | Something is left of the shared area after taking 0.005° off each side, so it is more than 0.01° wide ([section 11](#11-what-changed-in-the-implementation)) |
   | `98_7001`–`98_7007` | At least one grid point with the value concerned is inside the ENC area. `98_7002` ignores a one-cell margin along a domain extent, as the check suggests. |

This honours the notes in the check list's `OverlapNotes` and `Datums` sheets,
which the catalogue carries as `S158Part98Note`. Polygon work uses
NetTopologySuite, which `Datasets.S101` already references. Testing a grid
against polygons reuses the row-by-row fill in `GridScanline`.

### 5.2 Time

- A gridded S-104 or S-111 dataset is valid from its first to its last
  `TimePoint`. S-102 and S-101 have no validity period, so they overlap
  everything.
- Two periods overlap when they share more than an instant.
- **Successive forecasts are allowed.** The check list permits periods that
  overlap but aren't the same. So `98_3001` reports two S-104 or S-111 datasets
  only when their first and last times are both equal.
- S-104 Ed 2.0.0 §7.7.3 and S-111 Ed 2.0.0 §7.7.2 are stricter: they allow this
  only within one series from one producer. A series is known only by its file
  name, so we don't check that part.
- `98_7001` to `98_7007` ignore time. `98_7005` uses the largest speed at any
  time.

### 5.3 Scale

Read literally, `98_3001` and `98_3002` have no scale condition. ENC and S-102
schemes cover the same water at several scales on purpose, so a literal check
would report a Critical finding for every such set. S-102 Ed 3.0.0 §4.6 forbids
overlap only at the same maximum display scale. S-101 Ed 2.0.0 §4.5.3 forbids it only
for overlapping scale ranges, and so does S-98 Ed 3.0.0 §11.2.1 for other products.
The 2.0.0 draft adds the same limit.

- Compare two datasets only when their scale ranges (minimum to optimum display
  scale) overlap. For S-102, compare maximum display scales.
- S-101 cells have scales in `DataCoverage`. S-102 files don't, so theirs come
  from the catalogue. Two loose S-102 files with no catalogue go in `NotChecked`
  for `98_3001`.
- S-104 and S-111 without scales in the catalogue are compared anyway.
- "Largest scale ENC" in `98_7003` and `98_7007` is the finest cell at that
  place, from `CellScaleRanking`, as in display and route checks. `98_7001`
  compares every ENC under the grid.

### 5.4 S-124 and S-129 may overlap

`98_3003` names S-101, S-124 and S-129. It also defers to the overlap a product
specification allows, and S-124 Ed 2.0.0 §8.10 and S-129 Ed 2.0.0 §17.9 allow
any. So for those two products the check can never fail. The rule runs on S-101
only, where §4.5.3 allows the 5 m buffer at agreed data limits.

## 6. Single-dataset checks

`98_2001`, `98_3004` and `98_4001` read one dataset. They could go in the S-104,
S-102 and S-111 packs. We recommend keeping them in `S158Part98Rules`:

- S-158:98 asks whether data suits an ECDIS, not whether it follows its
  specification. S-104 allows observations (`dataDynamicity` 1), and `98_2001`
  would warn about every such dataset.
- They still run on each dataset in the set, including a set of one from an
  exchange set.

`98_4001` partly repeats `S104-R-4.2`, which is an Error, so a rule for S-104 would
report the same grid twice. S-111 has no extent rule. Implement `98_4001` for S-111
only, and count `S104-R-4.2` as its S-104 half. If
[#2191](https://github.com/philliphoff/EncDotNet.S100/issues/2191) adds an extent
rule to the S-111 pack, count the check as covered by the two.

[#2191](https://github.com/philliphoff/EncDotNet.S100/issues/2191) has since
replaced `S104-R-4.2` and added such a rule:
[section 11](#11-what-changed-in-the-implementation) says what that changed.

## 7. Checks that need interpretation

- **`98_7006`: don't implement.** It asks for the current's depth to be
  "consistent" with the charted depth, without saying what consistent means. It
  also takes `depthTypeIndex` 1 as "sea surface". In S-111 Ed 2.0.0 Table 12-11,
  1 is a height or depth from any datum. The coverage report lists the check as
  not implemented. We should raise it with the IHO sub-group.
- **`98_7004`: compare in place.** Compare each S-102 cell with the depth area it
  lies in, and each sounding or `valueOfSounding` with the cell it lies in. Run it
  only where the datums match, because otherwise the difference may be the datum's.
  `98_7001` reports that case.
- **`98_7007`: expect many findings.** S-102 surveys rarely fill their grid, so
  fill cells over a charted depth area are normal in real data. One finding per
  pair keeps this readable. S-104 grids leave land blank, which passes.
- **`98_1001`: compare datums, not codes.** WGS 84 and its UTM and UPS zones are
  compatible. S-102 on NAD83 against an ENC gets a finding.
- **`98_6001` and `98_6002`: which certificate?** The checks are about the data
  server's certificate. We take that as the one that signed the catalogue
  (`CATALOG.SIGN`), or else the ones in `CATALOG.XML`. What the fields should
  hold is known only from IHO working papers, so both checks are lenient:
  [section 11](#11-what-changed-in-the-implementation) says what they accept.

## 8. Relation to the S-98 display rules

The [S-98 rules](s98-interoperability.md) decide what is drawn. These checks report
problems in the data. They stay separate: a check never changes the display, and
a display rule never adds a finding.

They often look at the same situation:

| Situation | Display rule | Check |
|---|---|---|
| S-102 over an ENC | `R-101-102-A` and `R-101-102-B` draw S-102 in place of the ENC's depth areas and contours | `98_7003`, `98_7004` and `98_7007` report where the two disagree |
| S-102 tiles that meet | `R-102-102-A` joins their edges | `98_3001` reports an overlap wider than a cell |
| S-104 over land | `R-101-104-B` clips the surface to water | None: `98_7003` covers S-102 only |
| Different vertical datums | None. Water level adjustment has its own datum test. | `98_7001`, `98_7002` |

Three consequences:

- Rules fire only for *active* datasets. Checks cover every dataset in the set.
- Both should agree on facts. The set reuses `CellExtent`, `CellScaleRanking` and
  `SoundingDatumResolver` rather than computing its own.
- S-98 Ed 3.0.0 Appendix D-1.3 asks an ECDIS to show an overlap indication and
  let the user choose a producer. That is a display feature. It could use the
  overlap test from [section 5](#5-how-overlap-is-decided), but not the findings.

## 9. Decisions

The maintainer accepted every recommendation on 2026-12-22.

| # | Question | Decision |
|---|---|---|
| 1 | The model for a check over several datasets | A rule set over a set of datasets, in `Datasets.Pipelines` (§3.1) |
| 2 | How a finding names several datasets | `DatasetId` for the subject, plus `RelatedDatasets` (§4) |
| 3 | Whether to depart from the text of 1.0.0 on scale | Yes: compare datasets in the same scale range only, and keep 1.0.0's classes, Critical included, until 2.0.0 is published (§5.3) |
| 4 | Whether `s100 validate` runs the checks by default | Yes, for an exchange set or more than one file. An exchange set that passes today can then fail with exit code 6; `--suppress "S158-98-*"` ignores the findings. (§3.3) |
| 5 | Whether to report checks that couldn't run | Yes: `ValidationReport.NotChecked` (§3.4) |
| 6 | Whether S-57 cells count as ENCs | Not at first. The check list names S-101 only. A translated S-57 cell loads as `S101DatasetData`, so the set has to leave it out explicitly. The datum checks would be useful for S-57 with S-102, so revisit this after the first slice. |
| 7 | When SoundCharts gets the checks | After `s100`, as a command and not on every load (§3.3) |
| 8 | Whether to do the checks that the 2.0.0 draft deletes | `98_2001`: yes, it's a few lines. `98_4001`: for S-111 only, unless #2191 adds an extent rule there. `98_5001`: last. (§1) |

## 10. Slices

Assuming the recommendations:

| # | Slice | Checks | Status |
|---|---|---|---|
| 1 | Per-instance datum and domain extent in the S-102 and S-104 readers; `temporalExtent` and `optimumDisplayScale` in the catalogue reader | — | Done |
| 2 | `RelatedDatasets` and `NotChecked` | — | Done |
| 3 | The set, and overlap | `98_1001`, `98_2001`, `98_3001`, `98_3003`, `98_4001`, `98_7001` | Done |
| 4 | Values against the ENC | `98_7003`, `98_7004`, `98_7005`, `98_7007` | Done |
| 5 | Several vertical datums | `98_3004`, `98_7002` | Done |
| 6 | Exchange-set checks | `98_3002`, `98_5001`, `98_5002`, `98_6001`, `98_6002` | Done |
| 7 | `s100 validate` and `--list-checks` | — | Done |
| 8 | SoundCharts command | — | After the *All open datasets* scope |

Slices 1 to 6 cover 17 of the 18 checks, all but `98_7006`.

Tests use synthetic datasets: `S101DocumentWriter`, `S102DatasetWriter`,
`S104GriddedWriter` and `S111GriddedWriter` can write matching pairs. The S-164
v2.0.0 set `WLAOverlap` is a useful smoke test. It has one S-101 cell, one S-102
tile and two S-104 datasets for the same water.

## 11. What changed in the implementation

- **Water level adjustment mixed the instances of an S-104 dataset.** The
  proposal said that it trusts the root datum. It also treated every
  `WaterLevel.NN` instance's time steps as one series. So with two datums, a
  place could get a level on the wrong datum, or none. Each instance is now a
  series of its own, on its own datum. Datasets with one instance, which are
  the usual ones, give the same levels as before. The S-104 display and the MCP
  coverage sampler still treat the instances as one list of time steps:
  `S104CoverageSource.SelectTime`, `S104DatasetProcessor.SelectedStep` and
  `TimedGridSampler` each pick one step by time, so at a time that two instances
  share, only the first is drawn or sampled.
- **`WLAOverlap` can't fail `98_7001`.** The proposal expected at least one
  failure, because its S-102 and S-104 files are on different datums (12 and
  23). Its ENC has no `SoundingDatum`, so `98_7001` and `98_7004` are in
  `NotChecked`. The 2.0.0 draft's `98_7008` would report the pair. The set does
  give a `98_7003` and a `98_7007` finding.
- **The S-164 catalogues give S-102 no display scales.** Overlapping S-102 tiles
  are therefore in `NotChecked` for `98_3001`, even in an exchange set.
- **Boundaries need care.** `98_7003` asks for cells *within* an area and `98_7007`
  for cells that *intersect* one. Cells that the area's boundary passes
  through don't count for the first, and pass the second.
- **Depths need a tolerance.** S-102 depths are 32-bit, so 9.7 m is stored as
  slightly less than an ENC's 9.7. `98_7004` ignores differences up to 5 mm.
- **`98_7004` reads three feature types.** Many S-101 features have
  `depthRangeMinimumValue`, such as fairways and quality areas, where it isn't
  the depth of the seabed. The rule uses `DepthArea`, `DredgedArea` and
  `SweptArea`.
- **`98_1001` needs the GML readers to keep `srsName`.** Until then, each GML
  dataset that overlaps another is in `NotChecked`.
- **Catalogue coverages overlap by shape, not box.** `98_3002` compares the
  coverage polygons, because the boxes of neighbouring cells often overlap when
  the cells don't. A box stands in for a missing polygon only for S-102, S-104
  and S-111. Other datasets without polygons are in `NotChecked`. As for
  `98_3001`, S-102 datasets are compared at the same maximum display scale, and
  S-104 and S-111 ones only when their temporal extents are equal. S-124,
  S-129 and S-421 datasets may overlap. The check doesn't read the coverages of
  an S-128 catalogue that is in the set.
- **`98_5001` leaves file names to S-158:100.** `100_0286` already reports a
  support file outside its product's folder. `98_5001` reports what it doesn't:
  a dataset that uses another product's support file, and a support file shared
  by datasets of different editions of one product.
- **`98_5002` reads the catalogue's `dataType`**, not the file, and skips ISO
  metadata files.
- **The certificate checks test the form only.** `98_6001` accepts an IHO MRN
  with a producer code, or a name with a four-character code in it. It doesn't
  compare the code with the datasets' producer. `98_6002` accepts any role word,
  such as producer or administrator. The S-164 certificates (`DATA_PRODUCER`)
  therefore pass, although the proposal expected `98_6002` to report them.
- **No exchange set we have changes its result.** All 39 S-164 v2.0.0 sets, and
  the ones in `tests/datasets`, already failed `s100 validate` on S-158:100,
  S-158:101 or S-58 findings. `WLAOverlap` and `WaterLevelAdjustment` gain a
  `98_7003` warning and a `98_7007` error. The protected test sets gain a
  `98_6002` error. A set with no other failing finding can still go from exit
  code 0 to 6.
- **`98_4001` stays for S-111, without repeats.** The S-158:100 Part 10c rules
  (`S158Part100Hdf5Rules`) now report an S-104 or S-111 file whose bounding box or
  grid points are out of range (`100_0224`, `100_0227` and `100_0231`), and
  `S104-R-4.2` is gone. They don't cover `98_4001` fully: they don't run on the
  S-111 datasets of an exchange set, and don't report a grid whose cells pass
  180° when its points don't. So the rule stays, and
  `S158Part98Rules.WithoutRepeats` drops its finding when the file's own report
  has the same fault. An S-104 grid out of range in an exchange set is still not
  reported.
- **`98_2001` and `100_0222` both read `dataDynamicity`** and both stay.
  `100_0222` reports a code that S-104 doesn't allow. `98_2001` reports one that
  doesn't suit water level adjustment, such as 1 (observation), which S-104
  allows.
- **`s100 validate` takes an exchange set only on its own**, not with other
  files, so that each report has one shape.
