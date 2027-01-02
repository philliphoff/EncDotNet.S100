# EncDotNet.S100.Datasets.S57

This package reads IHO S-57 (Edition 3.1) Electronic Navigational Chart (ENC)
cells and translates them into the S-101 document model, so the S-101
Part 9A Lua portrayal in
[`EncDotNet.S100.Datasets.S101`](../EncDotNet.S100.Datasets.S101/README.md)
can draw them. An inland ENC cell is translated into S-401 instead. The package
also validates S-57 cells and reads and verifies S-57 exchange sets. Reference
it when you need the translation itself, its diagnostics, or the S-57 records.
To open and render an S-57 cell like any other dataset, use the
[`EncDotNet.S100`](../EncDotNet.S100/README.md) package.

This isn't an S-52 implementation. A translated cell is drawn with whatever the
S-101 portrayal catalogue produces for it. The mappings follow the IHO *S-57 to
S-101 Conversion Guidance* (S-101PT6 INF02A, draft 2021) and S-65 Annex B.

The S-57 records are read by the
[`EncDotNet.S57`](https://www.nuget.org/packages/EncDotNet.S57) package, which
is built on `EncDotNet.Iso8211`.

## Install

```bash
dotnet add package EncDotNet.S100.Datasets.S57
```

## Translate a cell

```csharp
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S57;

S57Dataset s57 = S57Dataset.Open("path/to/cell.000");

// S-401 for an inland ENC, otherwise S-101.
var translator = S57ToS101Translator.ForTarget(s57.TranslationTarget);
S101Document document = translator.Translate(s57);

// From here, use the S-101 pipeline.
S101Dataset cell = S101Dataset.FromDocument(document);
foreach (var feature in new S101VectorSource(cell).GetFeatures().Take(5))
    Console.WriteLine($"{feature.Id} {feature.FeatureType} ({feature.GeometryType})");
```

`new S57ToS101Translator()` always targets S-101.

To convert a cell from the command line, use `s100 s57 convert`. See
[Bringing S-57 into the pipeline](../../docs/s57-to-s101.md).

## Main types

- **`S57Dataset`**: opens a `.000` cell and exposes the parsed
  `EncDotNet.S57.S57Document`, the S-57 product specification it declares
  (`DeclaredProductSpecification`) and the `TranslationTarget` that follows
  from it. The static `TranslationTargetFor(document)` does the same for a
  document you've already parsed. The static `IsS57File(path)` tells an S-57
  `.000` file from an S-101 one. `ReadMetadata` reads a cell's extent and
  display scale window without translating or portraying it. See
  [Read metadata](#read-metadata).
- **`S57ToS101Translator`**: translates an `S57Document` into an
  `S101Document`. It maps object and attribute codes, splits multipoint
  soundings, builds the `information` complex attribute from textual
  attributes, and converts nodes, edges and area rings into S-101 spatial
  records. `ForTarget(target)` builds a translator for S-101 or S-401 from the
  bundled mapping and catalogues; `ForTarget(target, mapping)` takes your own
  mapping.
- **`S57TranslationTarget`**: the S-100 product a translation produces: the
  bundled feature catalogue the output is checked against, and the product
  specification and edition the translated document declares. `S101` is the
  default and declares the edition of the latest bundled S-101 catalogue
  (2.1.0), which the mapping follows. `S401` (edition 1.3.0) is for inland
  ENCs. Both share the S-101 document model. A target whose catalogue has no `RangeSystem` class (S-401)
  skips the `C_AGGR` → `RangeSystem` step and reports those aggregations as
  unmapped.
- **`S57ProductSpecification`**: the codes a cell can declare in its
  `DSID`/`PRSP` subfield: `1` (maritime ENC), `2` (Object Catalogue Data
  Dictionary) and `10` (inland ENC, as declared by IENC producers such as
  USACE). `TryParse` parses the raw subfield value.
- **`S57S101Mapping`**: the code mapping table, embedded from the IHO S-57 to
  S-101 conversion guidance. `ForSpec(spec)` returns the table for a target
  product: `Default` for S-101, or for S-401, `Default` restricted to the
  feature classes and attributes the bundled S-401 catalogue defines. See
  [Inland ENCs](#inland-encs).
- **`S101AllowedEnumValues`**: drops enumerated attribute values that the
  destination feature catalogue doesn't permit. `Default` reads the S-101
  feature catalogue; `ForSpec(spec)` reads another bundled catalogue, such as
  S-401, once per product. It loads on first use.
- **`S101FeatureAttributeBindings`**: has the same `Default` and `ForSpec`
  shape. It answers `DefinesFeatureType(code)` and `DefinesAttribute(code)`.
  `Binds` and `IsSingleValued` cover information types too, and
  `BindsInformationType(feature, association, informationType)` tells you
  whether a feature class can reference an information type (for example,
  S-401 `LockBasin` → `AdditionalInformation` → `TimeScheduleInGeneral`).
- **`S57TranslationDiagnostics`**: counts what a translation dropped. See
  [Translation diagnostics](#translation-diagnostics).
- **`S57ExchangeSetVerification`** and **`S57ExchangeSetCatalog`**: S-57
  exchange sets. See
  [Exchange-set integrity verification](#exchange-set-integrity-verification)
  and [Exchange-set cell enumeration](#exchange-set-cell-enumeration).

The `S57DatasetProcessor` that renders, picks and validates an S-57 cell is in
[`EncDotNet.S100.Datasets.Pipelines`](../EncDotNet.S100.Datasets.Pipelines/README.md).

## Read metadata

`S57Dataset.ReadMetadata` returns a `DatasetMetadata` without translating or
portraying the cell. It calculates the WGS 84 extent from the raw spatial
coordinates, using the `DSPM` coordinate multiplication factor, and reads the
display scale window for the whole cell. A host can use it to frame a view over
a folder of S-57 cells before loading each one in full.

The window comes from `ResolveCellMinimumDisplayScale(document)`: the larger
of the compilation scale (`CSCL`) and the largest feature `SCAMIN` in the
cell. `CSCL` is the largest scale the cell is meant to be viewed at (S-52
§3.1.7; S-65 Annex B §2.1.6 maps it to the S-101 optimum display scale). On its
own it would hide content that producers encode to stay visible further out.
For example, USACE inland cells are compiled at 1:5,000 with `SCAMIN` up to
1:300,000. `ResolveCompilationScale(document)` returns `CSCL` alone, which
ranks the cell against overlapping cells.

## Apply update files

S-57 cells come as a base cell (`.000`) and update files (`.001`, `.002`, …).

- `S57Dataset.Open(string)` reads a base cell only.
- `S57Dataset.Open(Stream, IReadOnlyList<Stream>)` reads a base cell and
  applies the update streams in order with `S57UpdateApplicator`. It refuses
  an update for another edition or one that doesn't follow on, skips updates
  a re-issue already holds, and reports an edition 0 update as cancelling the
  cell. `S57Dataset.UpdateReport` says what was applied, and its `Updates`
  list gives each update's `S57UpdateOutcome` and reason, in the order passed.
  The reason is in English. A message's `Text` is a `LocalizableText`, which a
  host can show in another language.
- In an exchange set, `S57DatasetProcessor` applies each base cell's updates
  from the same set the same way before translation, and exposes the report
  as `UpdateReport`.
- `s100 s57 convert` finds update files next to a loose base cell and applies
  them. It then writes the product that the updated cell's
  `TranslationTarget` names (S-401 for an inland ENC, otherwise S-101), unless
  `--target` overrides it. Its `--report` JSON carries each file's outcome,
  and `--strict-updates` exits with code 10 when one isn't applied.

## Translation behaviour

| Aspect | Translation |
|---|---|
| Object/attribute codes | Looked up via the embedded `S57S101Mapping` rules (S-57 numeric code → S-101 acronym/code). Unknown S-57 attribute codes pass through; unknown enumerated values are dropped if the S-101 FC declares an allowable list. |
| Multi-point soundings (`SOUNDG`) | Exploded into S-101 `MultiPoint` spatial records and a `Sounding` feature so each depth value is independently portrayable. The object's own attributes go through the normal attribute path, gated on what the FC binds on `Sounding` (S-65 Annex B § 11.3): `SCAMIN` → `scaleMinimum` (so soundings hide when zoomed out past it), `SORDAT` → `reportedDate`, `QUASOU` → `qualityOfVerticalMeasurement`, `TECSOU` → `techniqueOfVerticalMeasurement`, `STATUS` → `status`, `OBJNAM` → `featureName` and `INFORM` / `TXTDSC` → `NauticalInformation`. Attributes `Sounding` doesn't bind (`EXPSOU`, `SORIND`, …) are dropped and reported in the diagnostics. |
| `INFORM` / `TXTDSC` (English) | S-101: carried on a shared `NauticalInformation` **information type** (not on the feature) as a single `information` complex instance with `text` and/or `fileReference` and `language = "eng"`; the feature binds it via an `AdditionalInformation` / `theInformation` information association. A meta feature such as `QualityOfBathymetricData` binds no such association and carries the `information` instance itself. S-401: an `information` instance on the feature itself, one for `INFORM` (`text`) and one for `TXTDSC` (`fileReference`), where the class binds `information`; otherwise as for S-101. |
| National attributes (`NATF`) | S-57 keeps `NINFOM`, `NOBJNM`, `NPLDST` and `NTXTDS` in the feature record's `NATF` field (`S57FeatureRecord.NationalAttributes`), apart from the other attributes. The translator reads them along with the others, so they translate as the rows below describe; an S-57 attribute with no rule (such as `NPLDST`) is reported under `UnmappedAttributes`. |
| `NINFOM` / `NTXTDS` (national language) | S-101: carried as a second `information` instance on the same `NauticalInformation` record with the cell's national `language`. S-57 doesn't record it, so `S57NationalLanguage` infers it from the producing agency (`DSID` `AGEN`) where that settles it: `zho` for China, `jpn` for Japan, `ell` for Greece. Otherwise it's `und` (ISO 639-2 *undetermined*), as for Belgium, Canada or NOAA. Pass `nationalLanguage` to `Translate` to state it. It's never empty: that reads as English (S-65 Annex C §27.177, §2.4.12.1), so the text would come back merged into `INFORM`/`TXTDSC`. S-401: further inline instances, with the same `language`. |
| `OBJNAM` (English) | Carried as an S-101 `featureName` complex attribute instance with `name`, `language = "eng"` and `nameUsage` 1 (default name for chart display, S-101 DCEG 2.5.8). |
| `NOBJNM` (national language) | Carried as a separate `featureName` instance with the same national `language` as `NINFOM` and `nameUsage` 2 (alternate name for chart display). S-65 Annex C §2.5.8 / §27.132 convert `nameUsage` 1 and 2 back to `OBJNAM` and `NOBJNM`. |
| `LITCHR` / `SIGGRP` / `SIGPER` (light features) | On feature classes that bind it (`LightAllAround`, `LightFogDetector`, `LightAirObstruction`), assembled into a single `rhythmOfLight` complex attribute instance: `lightCharacteristic` (mandatory), plus `signalGroup` / `signalPeriod` when present, and any `SIGSEQ`-derived `signalSequence` phases nested inside (see the `C_AGGR` rows). An out-of-range `LITCHR` code drops the instance (its mandatory sub-attribute would be missing). On non-light features (`FogSignal`, `RadarTransponderBeacon`) `SIGGRP` / `SIGPER` remain directly-bound simple attributes. |
| `DATSTA` / `DATEND` (date ranges) | On feature classes that bind it, assembled into a `fixedDateRange` complex attribute instance with `dateStart` and/or `dateEnd` (both optional). |
| `PERSTA` / `PEREND` (periodic date ranges) | On feature classes that bind it, assembled into a `periodicDateRange` complex attribute instance. Both `dateStart` and `dateEnd` are mandatory in the S-101 FC, so the instance is emitted only when both endpoints are present; otherwise the lone endpoint is dropped (and reported by the translation diagnostics). |
| `SURSTA` / `SUREND` (survey date ranges) | On feature classes that bind it (`QualityOfBathymetricData`, `QualityOfNonBathymetricData`, `QualityOfSurvey`), assembled into a `surveyDateRange` complex attribute instance. `dateEnd` (`SUREND`) is mandatory, so the instance is emitted only when it is present; `dateStart` (`SURSTA`) is optional. |
| `CATZOC` (zone of confidence) | On `QualityOfBathymetricData` (the sole feature class binding the complex), carried as the `categoryOfZoneOfConfidenceInData` sub-attribute of a `zoneOfConfidence` complex attribute instance. The S-57 and S-101 enumerations are identical (1=A1, 2=A2, 3=B, 4=C, 5=D, 6=U); an out-of-range code drops the instance. For quantified zones (A1–C) the nested `horizontalPositionUncertainty` and `verticalUncertainty` complexes are populated from the CATZOC-implied accuracy values of the IHO CATZOC table (IHO S-4 §B-290), each as an `uncertaintyFixed` fixed-metre term plus, where the table defines one, an `uncertaintyVariableFactor` percentage-of-depth term (e.g. A1 → ±5 m + 5% horizontal, 0.5 m + 1% vertical). ZOC D and U are unquantified, so only the category is emitted. Where the `M_QUAL` itself carries `POSACC` or `SOUACC`, that value takes precedence: it becomes the `uncertaintyFixed` of `horizontalPositionUncertainty` or `verticalUncertainty` (with no variable factor), whatever the zone, and S-65 Annex C §3.1 / §3.2 convert it back. `fixedDateRange` has no `CATZOC`-side source and is left unpopulated. |
| `SOUACC` (sounding accuracy) | Outside `M_QUAL`, on a class that binds a top-level `verticalUncertainty` complex, `SOUACC` becomes its `uncertaintyFixed` (S-65 Annex B §2.2.3.4), and S-65 Annex C §29.40 converts it back. S-101 2.1.0 binds the complex on `DredgedArea`, `Obstruction`, `Wreck` and `UnderwaterAwashRock`. S-101 2.0.0 binds it on `DredgedArea` only; Annex B §6.1.2, §6.2.1 and §6.2.2 send a 2.0.0 hazard's `SOUACC` to a `SpatialQuality` information type, which the translator doesn't build, so there it's recorded as unmapped. |
| `CATPRA` (category of production area) | Feature-dependent. On `ProductionStorageArea` (`PRDARE`) it passes through to `categoryOfProductionArea`, whose enumeration shares codes 1–12 with S-57 `CATPRA`. On `OffshoreProductionArea` (`OSPARE`) the FC binds the *distinct* `categoryOfOffshoreProductionArea` enumeration, so the value is redirected and remapped (8 Tank Farm → 4, 9 Wind Farm → 1, 12 Solar Farm → 6); S-57 production categories with no offshore equivalent (quarry, mine, stockpile, power station, refinery, timber yard, factory, slag/spoil, production plant) are dropped. |
| `MORFAC` (mooring/warping facility) + `CATMOR` | S-101 has **no** `MooringWarpingFacility` class (it survives only in the sister product S-131); the S-101 portrayal catalogue wires the MORFAC symbols to `Dolphin.lua` (point) and `ShorelineConstruction.lua` (line/area), which sets the geometry default: **point → `Dolphin`, line/area → `ShorelineConstruction`**. `CATMOR` (a near-universal ~99.98% of corpus instances) refines specific point facilities that have their own S-101 class — **3 bollard → `Bollard`, 5 post/pile → `Pile`, 7 mooring buoy → `MooringBuoy`** — which redirect regardless of the geometry default (all such instances are points in practice). On the remaining point `Dolphin`s, `CATMOR` maps to `categoryOfDolphin`, but the S-57 and S-101 enumerations diverge (S-101: Mooring/Deviation/Berthing/Fender; S-57: dolphin/deviation-dolphin/bollard/tie-up-wall/pile/chain/mooring-buoy), so only the two coincident meanings are carried (1 dolphin → 1 Mooring Dolphin, 2 deviation dolphin → 2 Deviation Dolphin); 4 tie-up wall and 6 chain/wire/cable leave a `Dolphin` with no category. `CATMOR` is dropped wherever `MORFAC` redirects to a class that does not bind `categoryOfDolphin` (`Bollard`, `Pile`, `MooringBuoy`, `ShorelineConstruction`). |
| `M_NSYS` (navigational system of marks) + `ORIENT` | S-65 Annex B § 12.2: an `M_NSYS` with a value in `ORIENT` converts to **`LocalDirectionOfBuoyage`**, which binds `marksNavigationalSystemOf` (`MARSYS`) and `orientationValue` (`ORIENT`) directly. Any other `M_NSYS` stays `NavigationalSystemOfMarks`, which binds no orientation, so an empty (unknown) `ORIENT` is dropped there (a rule drop in the diagnostics). The inland twin `m_nsys` (17018) splits the same way for S-401 (IEHG conversion guidance 3.77 / 3.88). |
| `NATSUR` / `NATQUA` (seabed) | On `SeabedArea` (`SBDARE`, the sole feature class binding the complex), assembled into one or more `surfaceCharacteristics` complex attribute instances. The two S-57 lists are paired positionally: position *i* yields an instance carrying `natureOfSurface` = `NATSUR[i]` and `natureOfSurfaceQualifyingTerms` = `NATQUA[i]`. Both sub-attributes are optional, so a position with only one populated (e.g. `NATQUA` without `NATSUR`, the most common corpus case) still forms a valid instance; out-of-range enumerate codes are dropped individually. The lists are positional (S-57 UOC 7.1.2), so empty positions are kept: `NATSUR` "4,1,4" with `NATQUA` ",1," qualifies only the second surface. `SeabedArea` does **not** bind a top-level `natureOfSurface`, so on that feature `NATSUR` is routed exclusively into the complex; on other feature classes (`Coastline`, `LandRegion`, …) `NATSUR` remains a directly-bound simple `natureOfSurface`. |
| `SIGSEQ` (signal sequence) | Parsed into `signalSequence` complex attribute instances. The S-57 value is a `+`-separated list of phase durations in seconds where a parenthesised duration denotes an eclipse/silence phase; each phase becomes one instance carrying `signalDuration` (real seconds) and `signalStatus` (`1` = Lit/Sound for a bare duration, `2` = Eclipsed/Silent for a parenthesised one). On the light feature classes that bind `rhythmOfLight` the phases are **nested** inside that complex (its last sub-attribute per the FC), and are therefore emitted only when a `rhythmOfLight` instance is present (a valid `LITCHR`); on `FogSignal` / `RadarTransponderBeacon` `signalSequence` binds at the top level. Phases that do not parse as a real duration are dropped and reported. |
| Sector lights (`SECTR1` / `SECTR2` / `COLOUR` / `VALNMR` / `LITVIS` / `LITCHR` / `SIGGRP` / `SIGPER` / `SIGSEQ`) | A `LIGHTS` object carrying a sector arc (`SECTR1`/`SECTR2` present) is redirected from `LightAllAround` to **`LightSectored`**, and its light attributes are assembled into the mandatory `sectorCharacteristics` [1..*] complex: `lightCharacteristic` (from `LITCHR`, mandatory) plus optional `signalGroup`/`signalPeriod`/`signalSequence`, and one `lightSector` carrying `colour` (from the `COLOUR` list), `valueOfNominalRange` (`VALNMR`), `lightVisibility` (from the `LITVIS` list), and a `sectorLimit` whose `sectorLimitOne`/`sectorLimitTwo` `sectorBearing` come from `SECTR1`/`SECTR2` (three levels of nesting). Since each S-57 `LIGHTS` object encodes a single sector, one `LightSectored` feature is emitted per S-57 sector-light with one `lightSector` (conformant, as `lightSector` is [1..*]); **co-located sector arcs of one physical light — several `LIGHTS` objects sharing the same S-101 point — are merged into a single `LightSectored` feature carrying one `sectorCharacteristics` instance per arc** (see [Limitations](#limitations)). `LightSectored` binds none of these attributes at the top level, so all are diverted into the complex and none pass through as flat simple attributes. |
| Directional lights (`CATLIT` 1 / 16 + `ORIENT`) | A `LIGHTS` object whose `CATLIT` list contains 1 (directional function) or 16 (moiré effect) is also redirected to **`LightSectored`** (S-65 Annex B §12.8.6.1; the IEHG S-401 guidance matches). Its `ORIENT` becomes `lightSector` → `directionalCharacter` → `orientation` → `orientationValue`, with `moireEffect` = true for `CATLIT` 16. `orientation` is mandatory in `directionalCharacter`, so the complex is only emitted when `ORIENT` has a value. A directional light without `SECTR1`/`SECTR2` gets no `sectorLimit`, so the portrayal draws the direction line and oriented light flare. With a sector arc, it keeps its `sectorLimit`, which the portrayal draws in preference. `ORIENT` on a light that is not directional stays unconverted. `CATLIT` 1 and 16 have no `categoryOfLight` value and are still reported as dropped enumerate values. |
| `TOPSHP` / `COLOUR` / `COLPAT` (topmark) | A `TOPMAR` object is not an S-101 feature; it is a **slave** of a buoy/beacon/`LightFloat` master (linked by the master's `FFPT` with the master/slave relationship indicator). Its attributes are folded into the master's `topmark` [0..1] complex: `topmarkDaymarkShape` (from `TOPSHP`, the mandatory [1..1] sub-attribute), `colour` (from the `COLOUR` list, split into occurrences), and `colourPattern` (from the first `COLPAT` value). The fold happens only when the master resolves to one of the 12 S-101 classes binding `topmark`; a slave `TOPMAR` of a master whose class doesn't bind it (`Pile`, `InstallationBuoy`, `LightVessel`, `MooringBuoy`, …) is not converted, as S-65 Annex B §12.6 directs, and is counted under `TopmarksDropped`; a `TOPMAR` with no master/slave pointer (or only a peer relationship) stays unmapped. An instance whose mandatory `topmarkDaymarkShape` is missing or fails S-101 enumeration validation is rolled back and reported. The absorbed `TOPMAR` emits no feature of its own; the `TopmarksAbsorbed` diagnostic counts every `TOPMAR` consumed by a topmark-binding master (a rolled-back instance is still counted as absorbed even though no `topmark` is emitted). The `TOPMAR`'s `INFORM` describes the topmark, so it becomes the complex's `shapeInformation` (`language` "eng", `text`), which S-65 Annex C §29.24 converts back; its `SORDAT` has no home in the complex and is lost. |
| `HORCLR` (horizontal clearance) | Assembled into the mandatory `horizontalClearanceValue` [1..1] sub-attribute of a horizontal-clearance complex, selected per feature by the S-101 FC binding: `horizontalClearanceOpen` on `Gate` (`GATCON`) or `horizontalClearanceFixed` on the fixed-span classes that bind it (`SpanFixed`, `SpanOpening`, `Tunnel`, `ShorelineConstruction`, `StructureOverNavigableWater`, `Canal`, `DockArea`, `LockBasin`). The value is a real carried verbatim; the optional `horizontalDistanceUncertainty` has no S-57 source and is left unpopulated. On a feature binding neither complex `HORCLR` has no conformant home and stays unmapped — except on `BRIDGE`, where it moves to the bridge's span (see the `BRIDGE` row). |
| `VERCLR` / `VERCCL` / `VERCOP` / `VERCSA` (vertical clearances) | The rules target the complexes `verticalClearanceFixed` / `Closed` / `Open` / `Safe`. The translator assembles one where the resolved class binds it (e.g. `CableOverhead`, `PipelineOverhead`, `Conveyor`, `Crane`, `Tunnel`). The S-57 value goes to `verticalClearanceValue`; an empty (unknown) value stays empty, except on `verticalClearanceOpen`, whose value is optional. `verticalClearanceOpen` also gets `verticalClearanceUnlimited = false`. `VERACC` nests in each instance with a known value as `verticalUncertainty`/`uncertaintyFixed` (S-65 Annex B §2.2.4.3). A clearance whose complex the class doesn't bind is rule-dropped. S-401 sends a gate's `VERCLR` to `verticalClearanceOpen` (IEHG conversion guidance clause 3.55). S-65 has no such rule, so the S-101 translation drops it. Bridges are handled separately (see the `BRIDGE` row). |
| `ORIENT` (orientation) | On directional lights it goes into `directionalCharacter` (see the directional lights row). Otherwise it stays the top-level `orientationValue` on the classes that bind it directly (e.g. `RecommendedTrack`, `RadarLine`). On `NavigationLine`, `CurrentNonGravitational`, `TidalStreamFloodEbb` and `Crane` (and S-401 `Daymark`) it is assembled into the `orientation` complex, the only place those classes bind it. That lets the portrayal rotate current arrows and label navigation-line bearings (S-65 Annex B §3.3.1, §3.4, §10.1.1; IEHG conversion guidance clauses 3.27, 3.28, 3.32). |
| `SORDAT` (source date) | Mapped to the top-level `reportedDate` simple attribute (an `S100_TruncatedDate`), the S-57 `YYYYMMDD` value carried verbatim (matching the fidelity of `dateStart`/`dateEnd`). Because `SORDAT` is a near-universal S-57 attribute but the FC binds `reportedDate` on only ~50 feature classes, the mapping is gated on the resolved feature actually binding `reportedDate`; on a feature that does not (e.g. `Coastline`, `SeabedArea`, `LandRegion`, `DepthContour`, the light classes) `SORDAT` has no conformant home and stays unmapped. `SORIND` (source indication) has no general S-101 equivalent (the FC's `source` attribute binds only `UpdateInformation`) and is intentionally not mapped. On S-401, which binds a `sourceIndication` complex on most classes, `SORIND` goes verbatim into its `source` sub-attribute (IEHG conversion guidance). |
| `VALLMA` (value of local magnetic anomaly) | Assembled into the `valueOfLocalMagneticAnomaly` complex on `LocalMagneticAnomaly` (`LOCMAG`, the only feature that binds it). The value feeds the mandatory `magneticAnomalyValue` [1..1] real sub-attribute verbatim; the optional `referenceDirection` enum has no S-57 source and is left unpopulated. |
| `RADWAL` (radar wave length) | Assembled into the `radarWaveLength` complex on `RadarTransponderBeacon` (`RTPBCN`, binding it [0..2]). The list-typed S-57 value is a set of `value-band` pairs (e.g. `0.03-X` or `0.03-X,0.10-S`); each pair yields one complex instance carrying the mandatory `waveLengthValue` (real) and `radarBand` (text). A pair that does not split into both parts is dropped. |
| `CURVEL` (current velocity) | Assembled into the `speed` complex on `CurrentNonGravitational` (`CURENT`) and `TidalStreamFloodEbb` (`TS_FEB`). The value feeds the mandatory `speedMaximum` [1..1] real sub-attribute verbatim; the optional `speedMinimum` has no S-57 source and is left unpopulated. `speed` is mandatory on both classes, so without CURVEL the complex is still written with `speedMaximum` empty (null). |
| Primitives the S-101 class does not permit | S-65 Annex B (Ed 2.0.0). A point `DAMCON` becomes a `Landmark` with `categoryOfLandmark` 27 (dam) and, when `CONVIS` is absent, `visualProminence` 2, because `Dam` permits only curves and surfaces (§4.8.5); the dam-only attributes `Landmark` does not bind are dropped. A point `PIPSOL` becomes an `Obstruction` when a `DEPARE` or `DRGARE` covers it and a `Landmark` (with `categoryOfLandmark` empty (null), since Annex B names none, and `visualProminence` 2) when none does, because `PipelineSubmarineOnLand` permits only curves (§11.6.1); the pipeline attributes neither class binds are dropped. An area `RECTRC` is not converted, because `RecommendedTrack` permits only curves (§10.1.1); it is counted under `RuleDroppedObjectClasses`. A rule lists such primitives in `S57FeatureRule.DroppedPrimitives`. Before this, the S-101 rules drew both with the "?" default symbol. The NOAA base corpus has 1 point `DAMCON` and 96 area `RECTRC`. |
| Underwater hazard depths (`surroundingDepth`, `defaultClearanceDepth`) | S-52 derived these at display time (DEPVAL02, OBSTRN07, WRECKS05). The S-101 portrayal catalogue reads them as attributes instead, so the translator adds them to every class that binds them (`Obstruction`, `UnderwaterAwashRock`, `Wreck`). `surroundingDepth` is the least `DRVAL1` of the `DEPARE` / `DRGARE` objects under the hazard: containing a point, or overlapping a curve or surface. It is left out when no depth area lies under the hazard. `defaultClearanceDepth` is added only when the hazard has no `VALSOU`, from the tables in S-101 DCEG clause 30.1. It is the surrounding depth for a hazard that is always under water (`WATLEV` 3) with a sounding within or deeper than the surrounding range (`EXPSOU` 1 or 3). Otherwise a wreck takes 20.1 if non-dangerous (`CATWRK` 1, or the surrounding depth less 66 if larger), -15 for any other category, and 0 uncategorised and always under water or awash (`WATLEV` 3 or 5); an obstruction or rock takes 0.1 for a foul area (`CATOBS` 6) or always under water, 0 awash. Anything else is -15. Without either value the S-101 rules raise an error and the hazard is drawn with the "?" default symbol. Without `surroundingDepth` they treat every hazard shallower than the safety contour as an isolated danger. |
| `MLTYLT` (multiplicity of lights) | `numberOfFeatures`, verbatim, on the light classes that bind it (`LightAllAround`, `LightSectored`, `LightAirObstruction`). S-101 FC 2.1.0 binds it directly; with a 2.0.0 catalogue it goes into the `multiplicityOfFeatures` complex with `multiplicityKnown` set `true`. |
| `CONRAD` / `CATDIS` / `CATTRK` / `CATTSS` (Booleans in S-101) | S-101 models these S-57 enumerations as Boolean attributes, so each value is remapped to `true` or `false` (the S-100 Lua framework reads a Boolean as true only for `1` or `true`): **`CONRAD` 1, 3 → `radarConspicuous` = true, 2 → false**; **`CATDIS` 2, 3, 4 (pole, board, unknown shape) → `distanceMarkVisible` = true, 1 (not physically installed) → false**; **`CATTRK` 1 → `basedOnFixedMarks` = true, 2 → false**; **`CATTSS` 1 → `iMOAdopted` = true, 2 → false**. S-65 Annex C §27.146, §27.90, §27.1 and §27.112 give the inverses, so `CONRAD` 3 comes back as 1 and `CATDIS` 2 and 3 as 4. |
| `CATBRG` (category of bridge) | S-101 has no `categoryOfBridge`; per S-65 Annex B (Ed 1.2.0) § 4.8.10 the S-57 list is split across the enumerations and Boolean that `Bridge` binds. Each listed value is mapped: **1 fixed → `openingBridge` = false**; **2 opening → `openingBridge` = true**; **3 swing / 4 lifting / 5 bascule / 7 draw → `categoryOfOpeningBridge`** (same codes); **6 pontoon → `bridgeConstruction` 3**, **8 transporter → `bridgeConstruction` 5**, **10 viaduct → `bridgeConstruction` 2**, **12 suspension → `bridgeConstruction` 4**; **9 footbridge → `bridgeFunction` 3 (pedestrian)**, **11 aqueduct → `bridgeFunction` 4**. S-65 does not rule on **13 bridge arch**, which is an IENC extension of the attribute (IENC Feature Catalogue Ed. 2.4); the IEHG *S-57 ENC to S-401 Conversion Guidance* (Ed 1.3.0 draft 2) clauses 3.7 and 3.144 map it to **`bridgeConstruction` 1 (arch)**, and that rule is applied for both targets because `bridgeConstruction` 1 is “Arch” in the S-101 and the S-401 catalogue alike. `openingBridge` is emitted once for the whole list: true if any value is 2 or an opening-bridge category (so `CATBRG = 2,6` is an opening pontoon bridge), otherwise false. `bridgeFunction` is multi-valued; `bridgeConstruction` and `categoryOfOpeningBridge` are [0..1], so only the first such value is kept and later ones are reported under `RuleDroppedAttributes`. Values outside the list are dropped and reported under `DroppedEnumValues`. The value table lives in the `BRIDGE` feature rule (`DefaultRules`); `S101FeatureAttributeBindings.IsSingleValued` supplies the multiplicity. |
| `BRIDGE` → `Bridge` + `SpanFixed` / `SpanOpening` + `BridgeAggregation` | Follows S-65 Annex B (Ed 1.2.0) §4.8.10 and S-101 DCEG 6.6–6.8 / 25.4. A curve/surface `BRIDGE` becomes a `Bridge`. If it crosses navigable water it also gets a span component. That span is a **`SpanOpening`** when `CATBRG` contains 2, 3, 4, 5 or 7 (opening, swing, lifting, bascule, draw), otherwise a **`SpanFixed`**. The span shares the bridge's geometry and S-57 identity, and the `Bridge` links to it with a `BridgeAggregation` / `theComponent` feature association. The translator can't tell "navigable water" from one object, so it keys on the clearance the span class makes mandatory. A fixed span needs `VERCLR`, which feeds `verticalClearanceFixed` [1..1]. An opening span needs `VERCCL`, which feeds `verticalClearanceClosed` [1..1]. Presence is what counts: an S-57 empty (unknown) value still yields the span, with `verticalClearanceValue` populated as empty (null). A bridge without that clearance converts to a `Bridge` alone. The clearance attributes bind only on the spans, so they never appear on `Bridge`: `VERCLR`/`VERCCL`/`VERCOP` go to the `verticalClearanceValue` of `verticalClearanceFixed`/`Closed`/`Open`, and `HORCLR` goes to `horizontalClearanceFixed`. `HORACC` becomes that complex's `horizontalDistanceUncertainty` (§2.2.4.2). `VERACC` becomes the nested `verticalUncertainty`/`uncertaintyFixed` of each vertical clearance that has a known value (§2.2.4.3). `VERDAT` becomes the span's `verticalDatum` (§2.1.2). `SCAMIN` and `DATSTA`/`DATEND` are copied to the span so it displays and date-filters with its bridge. On an opening span, `verticalClearanceOpen` gets `verticalClearanceUnlimited = true` when `VERCOP` is absent, and `false` when `VERCOP` is present, even with an empty value. Clearance values with no home (e.g. `VERCLR` on an opening bridge, or any clearance on a bridge with no span) are recorded as rule-dropped. A **point** `BRIDGE` becomes a **`Landmark`**, because `Bridge` permits no point geometry. It gets `categoryOfLandmark = 26` (bridge) and, when `CONVIS` is absent, `visualProminence = 2` (not visually conspicuous). These are the defaults S-65 gives for the analogous point `DAMCON` → `Landmark` conversion (§4.8.5/§4.8.15). `CATBRG` and the vertical-clearance/datum attributes are dropped there. The `BridgeSpansEmitted` diagnostic counts spans. Across the 7,184-cell NOAA base corpus, the 20,413 `BRIDGE` objects (none of them points) yield 20,248 spans: 18,557 fixed and 1,691 opening. |
| `C_AGGR` of `BRIDGE` (+ `PYLONS` / `PONTON`, lights) → one `Bridge` | S-65 Annex B §4.8.10 asks producers to encode each span of a bridge over navigable water as its own `BRIDGE` object and to group them, plus any pylons or pontoons, with a `C_AGGR`. The converter should then build a single `Bridge` from them. A `C_AGGR` qualifies when it has at least one curve/surface `BRIDGE` member, every member resolves by LNAM, no `BRIDGE` member is a point or already claimed (each `BRIDGE` belongs to at most one collection; the first in document order wins), and no member is a navigation line or track (that makes it a track grouping through the bridge, e.g. NOAA US5WI3FK, left to the range-system handling). Any other member does not disqualify it: IENC collects fenders, notice marks, signal stations, mooring facilities and more with a bridge (IENC Encoding Guide 2.4.1, bridge clause H), and those convert on their own. Each member `BRIDGE` emits only its span. One aggregated `Bridge` is then emitted, carrying the `C_AGGR`'s feature identity, with a `BridgeAggregation` / `theComponent` association to every emitted span, pylon and pontoon, and a `StructureEquipment` / `theEquipment` association to every emitted light and signal station member (IENC collects with a bridge its vertical clearance indicators, `sistaw` `catsiw` 16, Encoding Guide clause I.3.3, and its bridge-passage traffic signal stations, `sistat` `catsit` 8, clause R.2.1). IENC places bridge lights on the navigable span and the piers bounding it with no master object (bridge light clause C), so collection membership is all that ties a light to its bridge: it is linked to the `Bridge`, the only S-401 structure that binds more than one light. Each link is gated on the target Feature Catalogue binding it, and a light listed by two collections is linked by the first only (S-101 binds a light to at most one structure); `BridgeEquipmentLinked` counts them. Its Bridge-level attributes come from a representative member, chosen in this order: the first opening member (S-101 requires an opening bridge when any span opens), then the first named member, then the first member. Any attribute carried on the `C_AGGR` itself (typically `OBJNAM`) takes precedence. If neither the `C_AGGR` nor the representative is named, the first named member supplies the name. Members' own names that differ from the one the `Bridge` carries are kept as further `featureName` instances that are not for chart display: `nameUsage` 3 (No Chart Display) in S-401, and no `nameUsage` in S-101, which lists only 1 and 2 (spans bind no `featureName` in either). The geometry is the members' geometry merged into one: curves are chained by shared nodes, and adjacent surfaces lose their shared edges. If the members don't join into a single curve or a single exterior ring (twin or dual bridges, parts separated by gaps), the `Bridge` is **multi-part** (S-100 Part 10a `SPAS` `0..*`): one chain of curve segments per connected run, walked from a free end, or one surface per exterior ring with the holes that lie inside it. An outline ring that lies inside another is a hole of the union (members around a gap), not a surface of its own. The renderers and query tools treat each part on its own. Only when the members mix curves and surfaces is the collection **not aggregated**: its members convert one by one, each as its own `Bridge` with its own geometry and name, and each light is linked to the nearest member `Bridge` (by S-57 geometry). A `Bridge` without geometry would have its name left undrawn by the S-101/S-401 portrayal. `BridgeCollectionsUnjoined` counts these collections. The `BridgeAggregationsEmitted` diagnostic counts these bridges. A `C_AGGR` that does not qualify falls through to the range-system handling in the next row. None of the local NOAA, French or IC-ENC cells contain a qualifying collection; of the 744 bridge collections in the 109 USACE inland cells, 743 aggregate (111 of them as multi-surface bridges) and 1 mixes curves and surfaces, and all 4,246 of their lights are linked. |
| Master/slave (`FFPT`) → `StructureEquipment` | S-57 ties the parts of an aid to navigation with master/slave feature pointers (UOC 12.1.1): the master (a buoy, beacon, landmark, …) names each slave (its light, fog signal, radar reflector, daymark, …) in its `FFPT` with the slave relationship indicator. Each slave that becomes a feature of its own is linked as `theEquipment` of a `StructureEquipment` association on the master's feature, where the target Feature Catalogue binds that pair (S-65 Annex C §18.2 converts it back to master/slave). A `TOPMAR` slave folds into the master's `topmark` instead (see the topmark row), and a light a bridge `C_AGGR` already links to its `Bridge` keeps that link, since equipment belongs to at most one structure. Pairs the FC doesn't bind (in the NOAA corpus, `Landmark` → `RadioStation`) are dropped and reported under `UnboundStructureEquipment`; the links made are counted in `StructureEquipmentLinked`. |
| `C_AGGR` (aggregation) → `RangeSystem` + `RangeSystemAggregation` | An S-57 `C_AGGR` collection whose members (resolved via its `FFPT` peer feature-pointers, keyed by LNAM) are all permitted `RangeSystemAggregation` components **and** include at least one navigational track (`NavigationLine`, `RecommendedTrack`, or `RecommendedRouteCentreline`) is mapped to a synthesised **geometry-less `RangeSystem`** collection feature (FC binds `theCollection` to a dedicated `RangeSystem` class, not to a member). One `RangeSystemAggregation` / `theComponent` feature association is emitted from the `RangeSystem` to each resolved member (this fills the `FeatureAssociationCatalogue` and `RoleCatalogue`). A two-phase pass allocates and registers every qualifying `RangeSystem`'s record before wiring associations, so nested `C_AGGR` members (`RangeSystem` is itself a permitted component) resolve without dangling references. A `C_AGGR` that has no track member or any non-permitted member has no S-101 home and stays unmapped (counted under `UnmappedObjectClasses`). `C_ASSO` (whose NOAA-corpus majority is `LandArea`-partition groupings) has no S-101 named-association equivalent and is left unmapped. |
| `NEWOBJ` virtual AIS aid to navigation → `VirtualAISAidToNavigation` | S-57 has no class for a virtual AIS aid to navigation, so producers encode one as a point `NEWOBJ` (OBJL 163) whose `CLSNAM` is "Virtual AtoN, *type*" (for example "Virtual AtoN, Isolated Danger"), with the matching `CLSDEF` and `SYMINS`. S-65 Annex C §21.3 / §27.199 write exactly that from a `VirtualAISAidToNavigation`, so the translator reads it back through the same table: the type name gives `virtualAISAidToNavigationType` (1–12), and the `SYMINS` symbol tells the two port and two starboard lateral types apart. `CLSDEF`, `CLSNAM` and `SYMINS` are then rule-dropped, since the type re-creates them. The object's other attributes (`OBJNAM`, `INFORM`, `SCAMIN`, …) translate as usual. Any other `NEWOBJ` stays an `S57UnknownObject`. |
| Dataset datums (`DSPM` `SDAT`, `VDAT`) | S-65 Annex B (Ed 2.0.1) §2.1.2 and §2.1.3. S-101 has no dataset-level datum for depths and heights held in attributes: they take it from `SoundingDatum` and `VerticalDatumOfData` meta features. When the cell has no `M_SDAT`, the translator adds a `SoundingDatum` with `verticalDatum` = `SDAT` over each coverage-available `M_COVR`, sharing its geometry. When it has no `M_VDAT`, it adds a `VerticalDatumOfData` with `verticalDatum` = `VDAT` the same way. Each keeps the agency and `FIDN` of its `M_COVR` and takes a `FIDS` of its own. A value of 0, or one the S-101 `verticalDatum` enumeration doesn't list, adds nothing; a rejected value is counted under `DroppedEnumValues`. An explicit `M_SDAT` or `M_VDAT` replaces the default for its class altogether: Annex B cuts the default around it instead, which isn't done. `SDAT` is also the datum of the vertical CRS in the `CSID` record (S-101 §5.3), written as CRS 2 after WGS 84 with the datum's feature catalogue code as `DTID`, so soundings' Z coordinates name it. Without a usable `SDAT` the `CSID` holds WGS 84 alone. |
| Object classes with no rule → `S57UnknownObject` | An object whose class has no `S57FeatureRule` isn't dropped (#1242). If it has geometry, it becomes an `S57UnknownObject` feature (`S57UnknownObject.FeatureTypeCode`) with the same geometry and feature identifier. Its attributes are `OBJL` (the S-57 object class code) and each S-57 attribute under its acronym, or `ATTL<code>` when the translator doesn't know the attribute, with the value as encoded. Neither the S-101 nor the S-401 catalogue defines the type, so the portrayal uses its Default rule and draws `QUESMRK1`: a symbol at a point, a line style along a line, and a symbol inside an area with its boundary dashed (plain boundaries) or in the "?" line style, all in viewing group 21010. This is how S-52 draws an object of unknown class (S-64 3.2.1), and it shows on the chart where the mapping has gaps; it is always on. `S57DatasetProcessor` names the feature in the pick report by its class, for example *Unknown S-57 object TS_PAD (138)* or *Unknown S-57 object (500)*, and adds a point's position. The class is still counted under `UnmappedObjectClasses`. An object without geometry (`C_ASSO`, say) is only counted. A class a rule drops on purpose (a rule with no S-101 class, `DroppedPrimitives`, a no-coverage `M_COVR`) stays dropped. |
| Spatial relationships | S-57 vector pointer records (`VRPT`, `FSPT`) translated to S-101 spatial associations and ring orientation. |
| Masking (`FSPT` `USAG` 3, `MASK` 1) | Carried into the feature record's `MASK` field (`S101FeatureRecord.Masks`; S-101 PS §4.8.3, Annex B B-5.1.33). S-65 Annex B §17 keeps the S-57 masking guidance (S-101 DCEG §2.5.10), and S-101 says with the mask indicator what S-57 says with two subfields: an edge with `USAG` 3 (truncated by the data limit) is masked `MIND` 1 (`TruncatedByDatasetLimit`), and an edge with `MASK` 1 is masked `MIND` 2 (`SuppressPortrayal`); `USAG` 3 wins when both are set. `MASK` 2 (show) and 255 add no mask. Each edge becomes one curve, so the mask names that curve (`RRNM` 120, `MUIN` 1), which the feature's ring composite curves reference; a merged `C_AGGR` bridge keeps only the masks of the curves its outline still uses. Portrayal leaves the masked edges' line work out, as it does for any S-101 cell. Over the NOAA corpus (7,184 cells) S-158:101 `101_0017` falls from 357,181 findings to 100 (meta features whose producer didn't truncate them), and `101_2002` now reports the 179 areas the producers mask whole, the cells S-58 `71a` reports. |
| Complex-attribute nesting | Every attribute row carries its ISO 8211 `PAIX` (S-100 Part 10a): the 1-based position of the complex attribute row it belongs to, or 0 for a row bound directly to the feature. The translator writes complexes in pre-order and sets `PAIX` from the Feature Catalogue's sub-attribute bindings in a final pass, so `zoneOfConfidence` → `categoryOfZoneOfConfidenceInData`, `featureName` → `name` / `language` and the deeper nests (`sectorCharacteristics` → `lightSector` → `sectorLimit` → …) are explicit in the output. The same pass sets `ATIX`, which numbers the attributes with one code under one parent, so two names are 1 and 2. |
| Feature identifiers (FOID) | Each S-101 feature keeps the agency, `FIDN` and `FIDS` of its S-57 object. A feature the translator derives from an object that also yields another feature (the `SpanFixed` / `SpanOpening` of a `BRIDGE`) keeps the agency and `FIDN` and takes the next `FIDS` (wrapping from 65535 to 0) that no feature in the dataset uses; the primary feature (`Bridge`) keeps the S-57 identifier. Distinct S-57 objects that share a FOID in the source keep it, so `S158-101-101_0005` still reports the source duplicate. `DerivedFeatureIdentifiersAssigned` counts the re-identified features. |
| List-valued enumerations (`COLOUR`, `NATSUR`, `CATLIT`, …) | S-57 encodes multiple enumerate selections as a comma-separated string (e.g. `COLOUR = "3,1"`). Each code is split into a separate S-101 attribute occurrence (distinct `ATIX`) and validated independently, so one invalid code no longer discards the whole attribute. |

## Inland ENCs

An S-57 cell that declares the inland ENC product specification
(`DSID`/`PRSP` = 10) is translated into S-401. `S57S101Mapping.ForSpec` builds
the S-401 table from the S-101 table:

- **Restricted to S-401.** `RestrictToFeatureTypes` limits the table to the
  feature classes the bundled S-401 catalogue defines. That clears 15
  deep-sea and natural-feature targets (for example `RAPIDS` → `Rapids` and
  `LITFLT` → `LightFloat`), which S-401 translation reports as rule-dropped.
  `RestrictToAttributes` also drops attribute targets that the S-401 catalogue
  doesn't define, such as `CATICE`. `CATBRG` stays, because its bridge
  category targets exist in both catalogues.
- **Inland rules** (internal `InlandRules`). These cover the 53 object
  classes and 91 attributes of the IEHG Inland ENC Feature Catalogue 2.4
  (codes 17000 and up). Rules are resolved by attribute code
  (`ResolveAttribute(ushort, …)`), so an inland code and its upper-case twin
  never hide each other.
- **Anchorage rules** (internal `S401AnchorageRules`, applied last). These
  replace the `ACHARE`/`achare` and `CATACH`/`catach` rules for S-401 only, so
  the S-101 table is unchanged.

The inland rules follow the IEHG *S-57 ENC to S-401 Conversion Guidance*:

- Most inland codes re-register a standard acronym in lower case (`bridge` =
  17011 for `BRIDGE` = 11) and reuse the standard rule, as the guidance
  prescribes. The rest map to the S-401 class or attribute whose alias is the
  IENC acronym (`notmrk` → `NoticeMark`, `wtwdis` → `waterwayDistance`).
- `hunits`, the unit of `wtwdis`, becomes `distanceUnitOfMeasurement` with the
  guidance's value changes: hectometres 4 → 7, statute miles 5 → 4, nautical
  miles 6 → 5. Feet has no S-401 code and is dropped. It's only emitted on the
  classes that bind it.
- A time schedule (`tisdge`) becomes an S-401 `TimeScheduleInGeneral`
  information record carrying `cattab`, `schref`, `shptyp`, `useshp`,
  `aptref`, `dirimp` and `SORDAT`. Every feature linked to it, through a
  `C_ASSO` or a feature pointer, references it with `AdditionalInformation`
  if its class can. The `C_ASSO` emits nothing itself. Every link is emitted,
  even beyond S-401's one `AdditionalInformation` per feature, because IENC
  encodes one schedule per ship type or period. A schedule that no emitted
  feature can carry (for example one on a `Bridge`, which only takes
  `ServiceHours`) is reported as rule-dropped, and the schedule attributes are
  dropped on features.
- The usable lock and dock dimensions `horcll` and `horclw` become
  `horizontalClearanceLength` and `horizontalClearanceWidth` where the class
  binds them. On `LockBasin`, which binds no width, `horclw` fills
  `horizontalClearanceFixed` unless `HORCLR` already does.
- The shore-power attributes of a bunker station (`catvol`, `catfrq`,
  `amoamp`, `catplg`, `shrnum`, `allcon`) become the sub-attributes of S-401's
  `powerCharacteristics`. The translator builds one instance per listed
  voltage and frequency on `BunkerStation`, and drops them elsewhere.
- The bridge arch collection `c_brga` emits no feature. The `SpanFixed` of its
  first member bridge links the other members' fixed spans with S-401's
  `BridgeArchAssociation`. A `c_brga` with fewer than two fixed spans is
  reported as rule-dropped.
- Inland bridges convert the same way as maritime `BRIDGE`: `CATBRG`
  categories on the `Bridge`, a `SpanFixed` or `SpanOpening` carrying the
  clearances, and point bridges as `Landmark`. The S-401 catalogue defines all
  of these. The IENC-only `CATBRG` value 13 (bridge arch) becomes
  `bridgeConstruction` 1 (arch), which keeps the arch a fixed span.
- The ship category, assembly and cargo ranges of a maximum permitted ship
  dimensions area (`lc_csi`/`lc_cse`, `lc_asi`/`lc_ase`, `lc_cci`/`lc_cce`)
  all convert. `lc_csi` is the one whose S-401 target has no `alias`, so its
  rule comes from conversion guidance clause 3.82 instead of from the
  catalogue.
- Four codes have no S-401 equivalent and are reported as rule-dropped:
  `NEWOBJ` and its three definition attributes (`CLSDEF`, `CLSNAM`,
  `SYMINS`).

The anchorage rules:

- Anchorage and anchor berth `CATACH` 10 (IENC "anchorage for
  pushing-navigation vessels") becomes `categoryOfAnchorage` 16 (conversion
  guidance clauses 3.3 and 3.4).
- An anchorage area whose `CATACH` is exactly 8 (small craft mooring area)
  becomes `MooringArea`, with `categoryOfMooringArea` 1 (clause 3.85).
- Clause 3.85's title reads "catach=1, 2, 3". Those are the S-401
  `categoryOfMooringArea` codes, not S-57 values: `CATACH` 1–3 are
  unrestricted, deep-water and tanker anchorages. So `CATACH` 1–3 stay on
  `AnchorageArea`.
- A list such as `7,8` also stays on `AnchorageArea` and keeps every code,
  because S-401 `categoryOfAnchorage` binds 8 too.

## Limitations

- **`M_COVR` areas with no coverage are dropped.** An `M_COVR` with
  `CATCOV = 2` ("no coverage available") isn't translated. S-101's
  `DataCoverage` feature always asserts coverage, so a `DataCoverage` for a
  no-data area would claim data over the cell's hole. Overlap suppression
  between cells of different scales would then blank the coarser cell there.
  `M_COVR` with `CATCOV = 1`, or with no `CATCOV`, translates to
  `DataCoverage` as usual. The `RuleDroppedObjectClasses` diagnostic counts the
  dropped ones.
- **Feature coverage.** Feature class coverage comes from the `<S100FC:alias>`
  (S-57 acronym) entries in the bundled S-101 feature catalogue. Across a
  3,636-cell NOAA ENC corpus, about 99% of feature instances translate. The
  classes left unmapped are collections with no S-101 named association
  (`C_ASSO`, and any `C_AGGR` that is neither a range system nor a bridge
  collection). Meta objects with no S-101 equivalent (`M_CSCL`, `M_HDAT`,
  `M_HOPA`, `M_PROD`, `M_UNIT`) are dropped by rule; `M_CSCL`'s scale doesn't
  reach `DataCoverage` yet. Objects
  that become S-101 attributes are folded into their host: `TOPMAR` folds into
  the master buoy or beacon's `topmark` complex through the S-57 master/slave
  relationship, and the master's other slaves become `theEquipment` of a
  `StructureEquipment` association where the Feature Catalogue binds the
  pair. Splits by geometry are handled where S-101 needs them
  (`MORFAC` → `Dolphin`/`ShorelineConstruction` by primitive, refined by
  `CATMOR`; point `BRIDGE` → `Landmark`). Bridges are split into a `Bridge`
  and its spans, a bridge `C_AGGR` becomes one `Bridge` with its span, pylon
  and pontoon components, and range-system `C_AGGR` collections become
  `RangeSystem` features. See the table above.
- **Attributes.** Most attribute rules map an S-57 attribute to a simple S-101
  attribute bound directly to the feature. A simple attribute passes through
  only when the resolved class binds it in the target feature catalogue.
  Otherwise it's counted in `RuleDroppedAttributes`, which matches the
  conversion guidance's "not converted" exceptions (for example `WATLEV` and
  `NATCON` on `Pile`, `COLOUR` on `SeabedArea`, and `CATTSS` on the parts of a
  traffic separation scheme). The complex attributes in the table above are
  assembled when the class binds them. Their sub-attributes are checked
  against the destination attribute's global enumeration, not the narrower
  `permittedValues` some complexes declare, in line with the rest of the
  pipeline. Sub-attributes of the other S-101 complex attributes are left
  unmapped. `SORDAT` → `reportedDate` applies only on the 50 or so classes
  that bind `reportedDate`. `SORIND` has no general S-101 equivalent and isn't
  mapped; S-401 carries it in `sourceIndication` > `source`.
- **Enumerated values.** Some S-57 enumerated values have different codes in
  S-101. Values the destination feature catalogue doesn't permit are dropped
  and reported in the diagnostics. List values are split into separate S-101
  occurrences first, so only the invalid codes are dropped, not the whole
  attribute. Where S-101 allows only one value, the first is kept and the rest
  are counted in `RuleDroppedAttributes`. In practice that's a `COLPAT` with
  several patterns. S-65 Annex B §2.4 asks the producer to keep the most
  important one, so check those features after converting.
- **Wrecks with a sounding and a category.** An S-101 `Wreck` takes
  `valueOfSounding` or `categoryOfWreck`, not both. As S-65 Annex B §6.2.1
  directs, a `WRECKS` with both keeps `VALSOU`, or `CATWRK` when `VALSOU` is
  empty; the other is counted in `RuleDroppedAttributes`. A cell viewed as
  S-57 is drawn from the translation, so a wreck with a sounding draws by its
  depth whatever its category was. S-401 output keeps both.
- **Unused nodes and edges.** Spatial records that no translated feature uses,
  such as the edges of an `M_COVR` with `CATCOV = 2`, are left out (S-158:100
  check 100_0030). `UnusedSpatialRecordsRemoved` counts them.
- **Sector lights.** Co-located sector arcs of one physical light are several
  S-57 `LIGHTS` objects, each with one sector (`SECTR1`/`SECTR2`), that resolve
  to the same S-101 point. They're merged into one `LightSectored` feature with
  one `sectorCharacteristics` instance per arc (the catalogue allows
  `[1..*]`). The light that comes first in the document is the primary; the
  others emit no feature of their own, and `SectorLightsMerged` counts them.
  Attributes outside the sector (height, status, name) come from the primary,
  as they're the same for every arc of a light in the NOAA data.
- **Zone of confidence uncertainty.** The nested uncertainty complexes of
  `zoneOfConfidence` (`horizontalPositionUncertainty`,
  `verticalUncertainty`) are filled in for zones A1–C from the IHO CATZOC
  accuracy table. Zones D and U have no quantified accuracy and carry only the
  category.
- **Textual information.** For S-101, `INFORM`, `TXTDSC`, `NINFOM` and
  `NTXTDS` become a `NauticalInformation` information type linked to the
  feature by an `AdditionalInformation` / `theInformation` association (the
  "fuller path" in the conversion guidance), not an inline `information`
  complex. The meta features, such as `QualityOfBathymetricData`, bind no such
  association, so on those the same `information` instances go on the feature
  itself (S-65 Annex B §2.3). Any other feature with one of the four attributes
  gets one `NauticalInformation` record, with an English instance, a national-language
  instance, or both. `NauticalInformationTypesEmitted` counts the records. The
  S-101 portrayal reads the linked record (`ProcessNauticalInformation`), so
  text and picture notes render as they did with the inline form. For S-401
  (`S57TranslationTarget.InlineTextualInformation`), each of the four becomes
  its own `information` instance on the feature, the IEHG conversion
  guidance's default. Some S-401 rules read the text from there, such as the
  `NoticeMark` text panel, and some classes, `NoticeMark` among them, bind no
  `AdditionalInformation` association. A class that binds the association but
  not `information` gets the `NauticalInformation` record; with neither, the
  text is counted in `RuleDroppedAttributes`.
- **Area rings.** An S-57 area's boundary edges (`FSPT`) are chained into
  rings by shared begin and end nodes, reversing edges where needed, not by
  their order in `FSPT`. S-57 lists all interior edges together (`USAG` =
  interior) whichever hole they belong to, so grouping by `USAG` would merge
  all of an area's holes into one boundary. That ring would jump between holes
  and draw long spikes. Chaining gives one closed ring per hole, and each
  becomes its own S-101 interior ring.
- **Bridge spans depend on the clearance attributes.** S-57 can't say whether
  a bridge crosses navigable water, so a `BRIDGE` gets a `SpanFixed` or
  `SpanOpening` only when it carries the clearance attribute that span class
  makes mandatory (`VERCLR` or `VERCCL`). A navigable bridge encoded without it
  converts to a `Bridge` alone, and its other clearances are dropped. So does
  an opening bridge encoded with `VERCLR` instead of `VERCCL`. The span type
  uses the same `CATBRG` test as the `Bridge`'s `openingBridge`, so a
  `SpanOpening` is only attached to an opening `Bridge`. Separate `BRIDGE`
  spans that no `C_AGGR` groups each convert to their own `Bridge` and span.
- **Collections.** Range-system and bridge `C_AGGR` collections are converted;
  other collections aren't. Across the 7,184-cell NOAA base corpus, the
  translator creates 2,083 `RangeSystem` features in 931 cells with 6,690
  component associations, and no collection is left without components or with
  dangling references. `RangeSystemsEmitted` counts them. Other `C_AGGR`
  groupings and all `C_ASSO` associations (mostly `LandArea` partition
  groupings) have no S-101 named association and stay unmapped. For S-401, a
  `C_ASSO` that links an inland time schedule is used by the time schedule
  conversion.

## Translation diagnostics

`S57ToS101Translator.Translate` has an overload that takes an
`S57TranslationDiagnostics`. When you pass one, the translator counts what it
dropped and why. Use it, for example, to audit a corpus for gaps in
`S57S101Mapping`:

```csharp
using EncDotNet.S100.Datasets.S57;

var diagnostics = new S57TranslationDiagnostics();
var document = new S57ToS101Translator().Translate(s57, diagnostics);

// Object classes in the data that have no mapping rule.
foreach (var (objl, count) in diagnostics.UnmappedObjectClasses)
    Console.WriteLine($"OBJL {objl}: {count}");
```

Pass `null`, or use an overload without the parameter, and nothing is
collected. The counters are:

- **Gaps**, where no rule exists: `UnmappedObjectClasses` and
  `UnmappedAttributes`. An unmapped object with geometry is still translated,
  as an `S57UnknownObject` drawn as "?" (see
  [Translation behaviour](#translation-behaviour)), and still counted here.
- **Drops by design**, where a rule exists but produces nothing:
  `RuleDroppedObjectClasses` and `RuleDroppedAttributes`.
- **Other losses**: `DroppedEnumValues` (values the feature catalogue
  rejects) and `FeaturesDroppedForNoGeometry`.
- **Totals**: `FeatureRecordsRead`, `FeaturesEmitted`, and the sounding
  counts (`SoundingFeaturesRead`, `SoundingFeaturesEmitted`,
  `SoundingPointsEmitted`, `SoundingFeaturesWithoutPoints`).
- **Synthesised features and links**:
  - `SectorLightsMerged`: co-located sector arcs merged into one
    `LightSectored`.
  - `TopmarksAbsorbed`: `TOPMAR` objects folded into a master that binds
    `topmark`.
  - `TopmarksDropped`: slave `TOPMAR` objects of a master that can't carry a
    `topmark`, which S-65 Annex B §12.6 doesn't convert.
  - `NauticalInformationTypesEmitted`: `NauticalInformation` records created
    for `INFORM`, `TXTDSC`, `NINFOM` and `NTXTDS`.
  - `RangeSystemsEmitted`: `RangeSystem` features created from range-system
    `C_AGGR` collections.
  - `TimeSchedulesEmitted`: S-401 `TimeScheduleInGeneral` records created for
    inland `tisdge` schedules.
  - `BridgeSpansEmitted`, `BridgeAggregationsEmitted`,
    `BridgeEquipmentLinked` and `BridgeCollectionsUnjoined`: bridge spans,
    aggregated bridges, linked lights and signal stations, and bridge
    collections that couldn't be joined.
  - `StructureEquipmentLinked`: master/slave relationships converted to
    `StructureEquipment`. `UnboundStructureEquipment` lists the pairs the
    Feature Catalogue doesn't bind, which aren't converted.
  - `UnusedSpatialRecordsRemoved`: spatial records left out because no
    translated feature uses them.
  - `DerivedFeatureIdentifiersAssigned`: derived features, such as bridge
    spans, given their own `FIDS`.

When a tracer listens to the `EncDotNet.S100.Datasets.S57` source, each
`Translate` call records an `s100.s57.translate` span, tagged with the cell
name, the target product and the feature counts in and out, with
`s100.s57.translate.spatial`, `s100.s57.translate.features` and
`s100.s57.translate.finish` spans for its stages. See
[Observability](../../docs/observability.md).

`s100 s57 convert` prints these counters as a summary and writes them as JSON
with `--report`. See [Bringing S-57 into the pipeline](../../docs/s57-to-s101.md).

## Validation

`S57DatasetProcessor.Validate()` runs `S58Rules.Default`, the IHO S-58 Ed
8.0.0 *ENC Validation Checks*, on the raw `EncDotNet.S57.S57Document` after its
updates are applied. The S-101 or S-401 translation isn't checked: problems
translating the cell are reported in the translation diagnostics, not as
findings. Findings about a feature or spatial record carry its location (a
point, or the envelope of its geometry), so the viewer's validation overlay can
mark them. Findings about one attribute also carry the object class and
attribute acronyms (`FeatureType`, `Attribute`); a 507 finding that any of
several attributes would fix has only the class. `S58RuleDescriptions` has
every rule's `Description`: what should be true of the data, in our own words.

### S-58 checks

Each rule in `S58Rules` implements one S-58 Ed 8.0.0 check. Its ID is `S58-`
plus the check number, its severity is the check's class (S-58 §1.2: C is
`Critical`, E is `Error`, W is `Warning`), and its `SourceCheck` names the
check and the clause it conforms to. The finding messages are written here;
S-58's own text isn't reproduced. Messages are `ValidationMessage`s, so a host
can translate them
([Validation messages](../EncDotNet.S100.Datasets.Pipelines/README.md#validation-messages)).
The check list and the check 2000 table are
generated from the S-58 PDF by
[`tools/s58-checks`](https://github.com/philliphoff/EncDotNet.S100/tree/main/tools/s58-checks).
The attribute sets and value limits of S-57 Appendix A (`S57AppendixA`) are
generated from the IHO Object Catalogue PDFs by
[`tools/s57-appendix-a`](https://github.com/philliphoff/EncDotNet.S100/tree/main/tools/s57-appendix-a).

| Rule ID | Severity | Checks |
|---------|----------|--------|
| `S58-540a` | Critical | The cell has its `DSID` and `DSPM` fields. |
| `S58-505` | Critical | The cell has an `M_COVR`, an `M_NSYS` and an `M_QUAL` meta object. |
| `S58-523` | Critical | `DSPM` `HDAT` is 2 (WGS 84). |
| `S58-524`, `S58-525`, `S58-1513` | Critical | `DSPM` `DUNI`, `PUNI` and `HUNI` are 1 (metres). |
| `S58-526` | Critical | `DSPM` `COUN` is 1 (latitude/longitude). |
| `S58-539` | Critical | `DSID` `PROF` is 1 (EN) or 2 (ER). |
| `S58-1504a`, `S58-1510a`, `S58-1549` | Critical | `DSPM` `VDAT`, `SDAT` and `CSCL` are populated. |
| `S58-1504b` | Error | `DSPM` `VDAT` is a high water or local datum. |
| `S58-1510b` | Error | `DSPM` `SDAT` is a low water or local datum. |
| `S58-1522b` | Critical | An update cell leaves `DSID` `UADT` empty. |
| `S58-1523b` | Critical | A base cell isn't issued (`ISDT`) before its `UADT`. |
| `S58-2000` | Error | Every value of a list or enumerated attribute is one the check 2000 table allows on the object class. A `*` row (every Appendix A value) passes any value. |

The §3.1 (S-57 data structure) Critical checks run on the parsed cell and its
chain-node topology. Coordinates stay in the cell's integer units, so the
spatial checks have the 1/COMF tolerance S-58 asks for.

| Rule IDs | Checks |
|----------|--------|
| `S58-3`, `S58-4`, `S58-5`, `S58-7`, `S58-8` | Record names are unique and valid (RCNM, RCID); feature identifiers (AGEN, FIDN, FIDS) are in range; a feature doesn't repeat an attribute. |
| `S58-9a`–`9c`, `S58-10c`, `S58-88a`–`88c` | FSPT `ORNT`, `USAG` and `MASK` take the values allowed for points, lines and areas. |
| `S58-12`, `S58-20a`, `S58-20b`, `S58-24`, `S58-82`, `S58-86` | Features have geometry of a primitive their class permits; no spatial record is orphaned; SOUNDG references SG3D; an edge is used once per feature; a point references one node. |
| `S58-13a`–`13d` | Line and area edges follow on in sequence and in direction. Edges that would chain in another order are 13a or 13c; edges that don't meet are 13b or 13d. |
| `S58-14`–`18c`, `S58-78`, `S58-80a`–`80c` | Area boundaries close, run clockwise (exterior) or counter-clockwise (interior), have one exterior referenced first, don't cross, and nest correctly. |
| `S58-2`, `S58-21`, `S58-22`, `S58-25a`, `S58-25c`, `S58-31`, `S58-84a`, `S58-84b` | Edges reference their beginning then end node by VRPT, both connected nodes; only edges have VRPT; SG2D doesn't repeat a node; connected nodes are on edges and isolated nodes aren't. |
| `S58-42`, `S58-54a`, `S58-74`, `S58-75`, `S58-77` | Skin-of-the-earth edges are shared in opposite directions; structures stand on a supporting object; floating depth contours fit their DEPARE or DRGARE; contours don't cross. |
| `S58-89a`, `S58-89b` | A master references each slave once, and a slave has one master. |
| `S58-99`, `S58-100`, `S58-101` | SG3D, SG2D and FSPT stay within their size limits. |

The §3.2 (ENC product specification) and §3.4 (use of the object catalogue)
Critical checks look at the cell's objects, attributes and data set fields, and
compare geometry across features. Areas are compared as polygons in cell
units; overlaps that only share an edge don't count, and slivers under one
square unit are ignored. An area whose polygon isn't valid is left out of
these comparisons, because the §3.1 checks already report it.

| Rule IDs | Checks |
|----------|--------|
| `S58-500`, `S58-544`, `S58-548b` | Features lie inside the data coverage (`M_COVR` CATCOV 1) and outside any area of no coverage (CATCOV 2); `M_COVR` objects don't overlap. |
| `S58-518a`, `S58-518b`, `S58-519a`, `S58-519b`, `S58-553`, `S58-554` | Skin-of-the-earth areas are Group 1 and everything else Group 2; together they cover exactly the data coverage without overlapping; Group 1 has no DATSTA, DATEND, PERSTA or PEREND; an edge on the coverage limit belongs to one Group 1 object. |
| `S58-504`, `S58-507`, `S58-511`, `S58-545`, `S58-546`, `S58-547` | No prohibited object class (CANBNK, `$AREAS` …) or attribute (SCAMAX, RECDAT …); every object class and attribute code is in the object catalogue; each attribute is in its object class's attribute set (Appendix A Chapter 1 as Supplement No. 3 amends it); the attributes S-58 marks mandatory are present. |
| `S58-551a`, `S58-1515a`, `S58-1679` | Attribute values have no C0 control characters; dates are CCYYMMDD, CCYYMM, CCYY, --MMDD or --MM; enumerated, float, integer and coded-string attributes have one value. |
| `S58-560a`, `S58-560b`, `S58-566` | Features that share a FOID match in class, attributes and primitive, and aren't points; a NEWOBJ is one of the virtual AtoN encodings. |
| `S58-531`, `S58-533`, `S58-534`, `S58-575`, `S58-1792` | The file name is `CCPXXXXX.EEE`; an update has no `UADT`; a cell cancellation (EDTN 0) holds only `DSID`; DSSI `DSTR` is 2 (chain-node); the cell doesn't cross 180°. |
| `S58-1554a`, `S58-1554b` | Group 1 and meta objects have no SCAMIN. |
| `S58-1617`, `S58-1651`, `S58-1775`, `S58-1804` | An area DAMCON is on LNDARE; a SWPARE doesn't overlap dry areas; light, fog signal and other equipment in the water has a structure as master or stands on a supporting object; an OBSTRN, UWTROC or WRECKS point isn't on a depth area's edge. |
| `S58-1681`, `S58-1683`, `S58-1694`, `S58-1696`, `S58-1789a`, `S58-1789b` | A one-way RECTRC, DWRTCL or RCRTCL runs within 5° of its ORIENT; a two-way one, or a NAVLNE, within 5° of ORIENT or its reciprocal; the RECTRC and NAVLNE of a `C_AGGR` agree within 3°. |
| `S58-1723`, `S58-1726`, `S58-1727`, `S58-1795a`–`1795f` | The parts of an aid to navigation share a node; `M_NSYS` objects with MARSYS cover the data without overlapping; a slave's DATSTA, DATEND, PERSTA and PEREND agree with its master's. |

Checks 547 and 26b skip cells of other product specifications (inland ENC,
AML), whose catalogues extend the IHO attribute sets. On the NOAA corpus
neither fires; on the IHO test cell AA400012 they report the same 24 and 2
findings as the reference validator's log.

Check 507 covers the attributes S-57 ENC PS §3.5.2 (Supplement No. 3 Ch. 4
§3.5.2.1) makes mandatory. The list and enumerated ones come from the `#` and
`(#)` markers of the check 2000 table. The others, such as DRVAL1 on DEPARE,
VALSOU on OBSTRN, NATION on EXEZNE or TIMSTA on T_TIMS, aren't in that table;
`S58Rules` lists them. An attribute encoded with no value counts as present.
Some attributes are only mandatory under a condition:

| Object class | Mandatory | Clause |
|--------------|-----------|--------|
| `LNDRGN` | CATLND or OBJNAM | UOC §4.7.1 |
| `SEAARE` | CATSEA or OBJNAM | UOC §8 |
| `SBDARE` | NATSUR or NATQUA | UOC §7.1 |
| `RESARE` | CATREA or RESTRN | UOC §11.1, S-58 check 509 |
| `WRECKS` | CATWRK or VALSOU (and always WATLEV) | UOC §6.2.1 |
| `M_NSYS` | MARSYS or ORIENT | UOC §12.2, S-58 check 509 |
| `CTNARE`, `PRCARE` | INFORM or TXTDSC | S-58 check 509 |
| `M_ACCY` | HORACC, POSACC, SOUACC or VERACC | |
| `LIGHTS` | CATLIT on air obstruction and fog detector lights (CATLIT 6 and 7); COLOUR and LITCHR on all others, and SIGGRP and SIGPER unless the light is fixed (LITCHR 1); ORIENT on directional and moiré effect lights (CATLIT 1 and 16); SECTR1 and SECTR2 together | UOC §12.8.1 |
| `BRIDGE` | CATBRG over navigable water (a DEPARE or DRGARE); then VERCLR on a fixed bridge and VERCCL on one that opens (CATBRG 2, 3, 4, 5 or 7) | UOC §4.8.10 |
| `CBLOHD`, `CONVYR`, `PIPOHD` | VERCSA or VERCLR over navigable water | |
| `OBSTRN`, `UWTROC`, `MARCUL` | VALSOU unless the object is partly submerged at high water or always dry (WATLEV 1 or 2) | |
| Classes with COLPAT | COLPAT when COLOUR has more than one value | UOC §2.4 |

UOC is S-57 Appendix B.1 Annex A, Ed 4.4.0. The non-enumerated attributes, the
"or" groups and the conditions follow the IHO report for the check's test
cell, AA400002: 507 reports the 220 findings it lists there, and nothing
else. A light with neither CATLIT nor LITCHR gets one finding for the pair.
The S-101 → S-57 converter only writes the mandatory attributes its Annex C
clauses name, so its output can have 507 findings for the others.

The §3.2 Error checks look at attribute values, relationships and the
data set's text, and are reported as `Error`.

| Rule IDs | Checks |
|----------|--------|
| `S58-501`, `S58-549`, `S58-550`, `S58-576` | The `M_COVR` objects cover a rectangle; DEPARE and DRGARE, and an UNSARE that holds DEPCNT, OBSTRN, SOUNDG, UWTROC or WRECKS, are covered by `M_QUAL`; `M_QUAL` objects don't overlap. |
| `S58-508a`, `S58-508b`, `S58-509`, `S58-512`, `S58-567` | Several COLOUR values come with COLPAT, and COLPAT with several COLOUR values; the attributes an object is meaningless without aren't empty; float and integer values aren't padded with zeros; a list attribute other than COLOUR, NATQUA and NATSUR doesn't repeat a value. |
| `S58-559a`–`559g`, `S58-568`, `S58-569`, `S58-570` | STATUS doesn't combine contradictory values (permanent and temporary, watched and unwatched …); PERSTA and PEREND come together and differ. |
| `S58-541b`, `S58-542`, `S58-557`, `S58-558`, `S58-543a`, `S58-543c`, `S58-543d` | SIGGRP of a rhythmic light, FOGSIG or RTPBCN is in brackets; SIGSEQ is a sequence of light and eclipse durations that adds up to SIGPER (to 0.05 s); TS_TSP has 29 values, a station name and HW or LW. |
| `S58-516a`, `S58-516b`, `S58-516c` | A slave is on its point master's node, on its line master, or inside its area master. |
| `S58-517a`, `S58-517b`, `S58-517c`, `S58-517e`, `S58-517f` | A collection object has no geometry and references at least two other features, each once, as peers. |
| `S58-520a`, `S58-520b`, `S58-520d`, `S58-520e`, `S58-551b` | DSSI AALL is 0 or 1 and NALL 0, 1 or 2; ATTF text has no lexical level 2 characters, and ATTF and NATF text stays within AALL and NALL; the delete character is only used by an update's modify instruction. |
| `S58-522`, `S58-572`, `S58-573`, `S58-574` | NOBJNM, NINFOM, NPLDST and NTXTDS come with OBJNAM, INFORM, PILDST and TXTDSC. |
| `S58-26b` | A float or integer attribute holds one number of its type, within the minimum and maximum S-57 Appendix A Chapter 2 gives it (ORIENT 0–360, SCAMIN at least 1 …). The resolution of a float isn't checked. |

Check 509 reports an attribute that is present with no value; a missing one is
check 507. Where S-58 names alternatives (CTNARE: INFORM or TXTDSC; M_NSYS:
MARSYS or ORIENT; RESARE: CATREA or RESTRN), one known value is enough. S-58
also lists CATLIT on LIGHTS, but only for air obstruction and fog detector
lights, which only CATLIT itself tells apart, so LIGHTS isn't checked. Check
508a only looks at object classes that take COLPAT (a COLPAT row in the check
2000 table): SBDARE lists one colour per NATSUR value and has no COLPAT. On
the NOAA ENC corpus (7,184 cells) most §3.2 Error findings are 509: about
12,700 DEPARE areas in 731 cells have an empty DRVAL1, which S-58 names
explicitly.

The §3.1 Error checks look at edges, relationships, attribute ranges and
where features lie against land and water. Like the Critical checks, they
compare geometry in cell units with a tolerance of one unit (1/COMF): a line
or area "runs into" an area only when it reaches more than one unit inside it.

| Rule IDs | Checks |
|----------|--------|
| `S58-1`, `S58-79`, `S58-81`, `S58-87` | No edge runs along another edge (or itself) for a segment; edges of one line feature cross only at a connected node; no two soundings share a position; an edge doesn't repeat a vertex. |
| `S58-10a`, `S58-10b`, `S58-11`, `S58-71b` | A point's FSPT `ORNT` and `USAG` are 255; an edge used with `USAG` 3 (truncated by the data limit) is an `M_COVR` edge; a line feature masks no edge. |
| `S58-46`, `S58-47a`, `S58-47b`, `S58-48`, `S58-49`, `S58-97` | DATEND is after DATSTA and SUREND not before SURSTA; a sector light has both SECTR1 and SECTR2, on different bearings (0 and 360 are one); SCVAL2 isn't below SCVAL1 nor DRVAL2 below DRVAL1. |
| `S58-50` | A RECTRC on fixed marks (CATTRK 1) and a NAVLNE are straight: every vertex is within 0.5 mm at the compilation scale of the rhumb line or great circle between the ends. |
| `S58-52a`, `S58-52b`, `S58-53a`, `S58-53b`, `S58-56` | LNDELV, SLOGRD, SLOTOP and BUAARE lie on land; a point LNDELV may also stand on a drying wreck. |
| `S58-57a`–`57d` | A coastline bounds a LNDARE (or a mangrove VEGATN, for CATCOA 7) or lies on land; it doesn't have land on both sides unless one side is being built (CONDTN 1, 3 or 5); and inside land it doesn't lie on a built SLCONS or DRYDOC. |
| `S58-61a`–`61c`, `S58-93a`–`93c`, `S58-76`, `S58-63` | Features always under water (WATLEV 3) are in water, not on land or a drying DEPARE; features that cover and uncover or are awash (WATLEV 4, 5) aren't on land; DEPCNT doesn't run into LNDARE, FLODOC, HULKES or PONTON; a RECTRC doesn't meet those or anything that dries (WATLEV 1, 2). |
| `S58-67a`, `S58-67b`, `S58-72a`, `S58-72b`, `S58-96`, `S58-98` | No duplicate features or collections; master–slave and collection links form no loop; a slave isn't also a master; peer relationships involve a collection; every related feature is in the cell. |
| `S58-95` | The DSID and DSPM comments are ASCII (lexical level 0). |

With them come the last §3.2 Errors that can run on the parsed cell. `S58-513`
reports a geo object that repeats the value of an attribute its covering meta
object carries for it: `M_ACCY` POSACC and SOUACC; `M_QUAL` POSACC, SOUACC,
SURSTA, SUREND and TECSOU; `M_SREL` QUAPOS, QUASOU, SURSTA, SUREND and TECSOU;
`M_VDAT` VERDAT. `S58-555b` checks the record order: soundings, then other
isolated nodes, then connected nodes, and meta features before geo features.
Applying updates appends records, so `S58Rules.Default` checks the order only
on a cell with `UPDN` 0, and `S58Rules.UpdateFileRules` checks each update
file. Two file checks are in `S58Rules.ExchangeSetRules`: `S58-94` (an update's
FSPC and FSPT leave the feature's pointers as they were) and `S58-502` (a
dataset file is over 5 MB, 5 × 2²⁰ bytes).

On the NOAA ENC corpus (7,184 cells) these checks report eight findings in
all: three recommended tracks that touch land (63), a bent navigation line
(50), two cells that list an `M_QUAL` after their soundings (555b) and one
pair of identical `C_ASSO` (67b).

The §3.4 Error checks on S-57 UOC §2 and §3 compare attributes with the meta
objects that cover a feature and with the DSPM fields. "Lies in" a meta area
means within one unit (1/COMF) of it for a point, and reaching more than one
unit into it for a line or area.

| Rule IDs | Checks |
|----------|--------|
| `S58-1502`, `S58-1503`, `S58-1505`–`1508`, `S58-1511`, `S58-1512a`–`1512c` | No spatial record has HORDAT; VERDAT comes with a vertical distance; `M_VDAT` and `M_SDAT` don't repeat DSPM VDAT and SDAT or overlap; features with a vertical distance or depth, and SOUNDG soundings, lie wholly inside or outside each datum area, and no sounding is on its boundary. |
| `S58-1515b`, `S58-1517`, `S58-1764` | SORDAT, SURSTA and SUREND are S-57 dates; TIMSTA and TIMEND are `hhmmss` (with `Z` or `±hhmm`); a permanent feature (STATUS 1) has no PERSTA or PEREND. |
| `S58-1525`, `S58-1529`–`1539`, `S58-1541` | `M_QUAL` doesn't have both POSACC and DRVAL1; its POSACC and SOUACC are better than its CATZOC, and its SURSTA is the oldest of the `M_SREL` it covers; features don't repeat its TECSOU or SOUACC (or the SOUACC its CATZOC stands for); DRGARE, UWTROC, WRECKS and OBSTRN SOUACC is better than the CATZOC and SOUACC where they lie; SOUNDG doesn't repeat the `M_SREL` QUASOU. |
| `S58-1544`, `S58-1545`, `S58-1546` | `M_ACCY` has no HORACC, SOUACC or VERACC; HORACC comes with HORCLR and VERACC with a vertical clearance. |
| `S58-1550`, `S58-1551a`, `S58-1553` | `M_CSCL` doesn't repeat DSPM CSCL or overlap; SCAMIN is a smaller scale than the compilation scale where the feature lies (its `M_CSCL`, else CSCL). |
| `S58-1557`–`1562` | T_HMON and TS_PRH use a harmonic method (T_MTOD 1, 2), T_NHMN and TS_PNH the non-harmonic one (3), and the non-harmonic ones are in a `C_ASSO` with a time series or harmonic prediction. |
| `S58-1766`, `S58-1798` | PICREP, TXTDSC and NTXTDS name one file; INFORM and NINFOM are at most 300 characters. |

The CATZOC accuracies are the S-4 B-290 values (A1 ±5 m and 0.5 m + 1% of
depth, A2 ±20 m and 1 m + 2%, B ±50 m and 1 m + 2%, C ±500 m and 2 m + 5%);
a feature's depth is its VALSOU (DRVAL1 for DRGARE). 1531 compares `M_QUAL`
SOUACC with the fixed term only and doesn't check TECSOU, which has no
accuracy. On the NOAA ENC corpus most findings are 1515b: about 1,160 SORDAT
values in 25 cells written `CCYYMM00`, which isn't an Annex A date (`CCYYMM`
is). 1531 reports 42 `M_QUAL` with POSACC 5 at CATZOC A1, which S-58 counts
as no better than the zone.

The §3.4 Error checks on S-57 UOC §4 (topography, coastline, ports,
natural and cultural features) are mostly about attributes an object class
may not carry; the rest check how features fit the land and water around
them. "Shares an edge" means the two features reference the same edge.

| Rule IDs | Checks |
|----------|--------|
| `S58-1564`, `S58-1567`, `S58-1570`–`1572`, `S58-1575`, `S58-1582`, `S58-1583`, `S58-1585`–`1587`, `S58-1591`, `S58-1593`, `S58-1594`, `S58-1598`, `S58-1600`, `S58-1601`, `S58-1608`, `S58-1610`, `S58-1611`, `S58-1616`, `S58-1618`, `S58-1626`–`1629`, `S58-1631`–`1636` | The object class doesn't carry an attribute UOC §4 rules out for it (VERACC, VERDAT, HORACC, NATCON, NATQUA, BURDEP or CONVIS), even empty. `S58Rules.ProhibitedAttributeRules` lists them. |
| `S58-1565`, `S58-1566`, `S58-1620` | Every LNDARE edge is shared with a coastline, construction, gate or dam line, a water, dock, tunnel or coverage area, another LNDARE, or a structure that dries; a coastline or SLCONS line on inland water also bounds a depth area or other water-side object; a DYKCON edge between land and water is shared with a SLCONS line without CATSLC. |
| `S58-1568`, `S58-1569`, `S58-1580`, `S58-1605` | Area SLCONS, GATCON and ICEARE lie on the Group 1 areas UOC §4 names; an area SLCONS that is under water, covers and uncovers or is awash lies on DEPARE or UNSARE. |
| `S58-1573`, `S58-1584`, `S58-1619`, `S58-1637` | DRYDOC, area DYKCON, and area MORFAC and PYLONS that dry (WATLEV 1, 2, 6) lie on land. |
| `S58-1578`, `S58-1597`, `S58-1613`, `S58-1623` | A GATCON with VERDAT has VERCLR; a RIVERS doesn't repeat a SEAARE's geometry; a TUNNEL over a CANALS has no clearances; a PYLONS that touches a bridge over water is a bridge pylon or pier (CATPYL 4, 5). |
| `S58-1797` | No point BRIDGE, GRIDRN, PIPSOL, RAPIDS, ROADWY, RUNWAY, TUNNEL or WATFAL, point DAMCON other than a dam, point PRDARE without CATPRA, or area SLOGRD ECDIS doesn't show (no CATSLO, or CATSLO 1–5 or 7 without CONRAD 1). |

A cell can't show bridge supports it leaves out, so 1623 only reports a
`PYLONS` that touches a bridge over water and isn't CATPYL 4 or 5. Requiring
a pier under every such bridge would flag most NOAA bridges, which encode no
piers. On the NOAA ENC corpus (7,184 cells) these checks report eight
findings: six LNDARE edges nothing else shares (1565) and one area SLCONS
outside its Group 1 areas (1568, 1569).

The §3.4 Error checks on S-57 UOC §5 and §6 (depths, rocks, wrecks and
obstructions) compare depths with the depth areas around them.

| Rule IDs | Checks |
|----------|--------|
| `S58-1639`, `S58-1640`, `S58-1642`, `S58-1647`, `S58-1650`, `S58-1656`, `S58-1658`, `S58-1664` | DEPCNT, SOUNDG, DEPARE, DRGARE, SWPARE, UWTROC, WRECKS and OBSTRN don't carry the attributes UOC §5 and §6 rule out (VERDAT, VERACC, SOUACC, VERLEN). They are in `S58Rules.ProhibitedAttributeRules`. |
| `S58-1641`, `S58-1768a`, `S58-1768b` | An UWTROC isn't on a sounding; a sounding inside a DEPARE isn't at its DRVAL1 (unless the area is an isolated shallow area, bounded by one DEPCNT whose VALDCO is at least DRVAL1), nor inside a DEPARE or DRGARE shallower than its DRVAL1. |
| `S58-1649`, `S58-1652`–`1655`, `S58-1782` | A DRGARE's SOUACC is better than its `M_QUAL`'s; a SWPARE with the geometry of an `M_QUAL` has its DRVAL1, and that `M_QUAL` has no POSACC; a SWPARE doesn't repeat its `M_QUAL` SOUACC, takes TECSOU 6, 8 or 13, and doesn't overlap another. |
| `S58-1659a`–`1661c`, `S58-1665a`–`1667c`, `S58-1772a`–`1772b`, `S58-1774a`–`1774c` | The EXPSOU of a WRECKS, OBSTRN or UWTROC agrees with its VALSOU and the depth area it lies in: within the range (EXPSOU 1 or none) means deeper than DRVAL1 and no deeper than DRVAL2; shoaler (2) means no deeper than DRVAL1; deeper (3) means deeper than DRVAL2, or than DRVAL1 of a DRGARE without DRVAL2. |

A feature that reaches several depth areas (a point on their shared edge, or
an obstruction line or area across them) fails an EXPSOU check only when it
fails against every one: EXPSOU describes the feature against the depth
around it, and an obstruction across a contour is within one range and
outside the other. 1652 compares DRVAL1 only when both objects give one. On
the NOAA ENC corpus (7,184 cells) these checks report 34 findings: 29 EXPSOU
disagreements (1772a 13, 1666 7, 1665a 6, 1659a 3), mostly a VALSOU equal
to the area's DRVAL1 with no EXPSOU, and five soundings at or above their
depth area's DRVAL1 (1768a, 1768b).

The §3.4 Error checks on S-57 UOC §7–§11 (seabed, moorings, tracks and
routeing measures, cables, pipelines and offshore installations):

| Rule IDs | Checks |
|----------|--------|
| `S58-1675`, `S58-1678`, `S58-1691`, `S58-1695`, `S58-1697`–`1699`, `S58-1701`, `S58-1708`, `S58-1713`, `S58-1715`–`1718`, `S58-1720` | The object classes don't carry the attributes UOC §7–§11 rule out (VERACC, VERDAT, DRVAL2, CONDTN). They are in `S58Rules.ProhibitedAttributeRules`. |
| `S58-1673a`, `S58-1677` | SBDARE NATSUR values are separated by commas or slashes only; a MORFAC with BOYSHP is a mooring buoy (CATMOR 7). |
| `S58-1791a`, `S58-1791b` | A leading line bearing a recommended track (NAVLNE, CATNAV 3) and a RECTRC based on fixed marks (CATTRK 1) share geometry. |
| `S58-1684` | A measured distance mark (CATSPM 17) is in a C_AGGR. S-58 also asks for that C_AGGR to sit in another one with the track to follow; read literally, its condition only fails when both are missing, so a mark in a C_AGGR passes. |
| `S58-1685a`, `S58-1685b`, `S58-1686`–`1690`, `S58-1692` | A TSSBND is only the scheme's outer limit; TSELNE and TSEZNE separate the pairs of routeing parts UOC §10.2 names (a TSEZNE may surround one roundabout); a TSSCRS meets four or more lanes and, like a TSSRON, doesn't overlap a TSEZNE; a DWRTPT lies on DEPARE and DRGARE areas. |
| `S58-1700`, `S58-1703`, `S58-1704`, `S58-1706`, `S58-1707` | TESARE doesn't overlap EXEZNE; CBLSUB isn't a transmission line and CBLARE isn't for transmission lines or mooring cables; a CBLOHD with VERDAT has VERCLR or VERCSA; cables and pipelines take CONDTN 1 or 5 only. |

Features that reach the data coverage boundary are skipped by 1686, 1687,
1791a and 1791b, because the lanes they separate or the track they lie on
can be in the next cell. 1686 and 1687 count routeing parts that touch the
feature as well as those that share its edges. Expected findings
(`S58ExpectedFindings`) cover check 2000 only, so a converted CBLSUB that
keeps CATCBL 3 under S-65 Annex C §14.2 is still a 1703 finding. On the
NOAA ENC corpus (7,184 cells) these checks report four findings: three
tracks or leading lines without their partner (1791a, 1791b) and one TESARE
over an EXEZNE (1700).

The §3.4 Error checks on S-57 UOC §12 (aids to navigation) and §15
(collections):

| Rule IDs | Checks |
|----------|--------|
| `S58-1730`–`1734`, `S58-1736`–`1742`, `S58-1744`–`1747`, `S58-1749`, `S58-1760`, `S58-1761` | Beacons, buoys, daymarks, light floats and vessels, topmarks, retroreflectors, lights, radar stations and radar reflectors don't carry the attributes UOC §12 rules out (VERACC, VERDAT, HORACC, VERLEN, HEIGHT, MARSYS). They are in `S58Rules.ProhibitedAttributeRules`. |
| `S58-1721`, `S58-1762` | A RADRFL isn't related to a beacon, buoy, light float or light vessel, and doesn't lie on a point or area that takes CONRAD; the object carries CONRAD 3 instead. |
| `S58-1728`, `S58-1735a`, `S58-1735b` | M_NSYS objects with ORIENT don't overlap; beacons, buoys and lights don't repeat the MARSYS of their M_NSYS. |
| `S58-1750`–`1752`, `S58-1754`–`1758`, `S58-1790a`–`1790c` | A light on a buoy has no HEIGHT; ORIENT only on directional or moiré lights, never with sector limits, and not on a light (or a light whose structure is) aggregated with a track; a fixed light has no rhythm; VERDAT doesn't repeat the M_VDAT or DSPM VDAT; disposed lights have MLTYLT above 1; an emergency light shares its position with a primary light. |
| `S58-1759`, `S58-1777` | An RDOSTA with ORIENT is a directional radiobeacon; every feature a collection references is in the cell. |
| `S58-1729` | A lateral, cardinal, isolated danger or safe water beacon or buoy whose MARSYS (its own, or its M_NSYS's) is IALA A or B has that system's colours, and its topmark and light (slaves, or TOPMAR and LIGHTS on its node) fit: lateral main colour red or green by side and system, no starboard cone on a port-hand-type mark or can on a starboard-hand-type one; cardinal black and yellow with the CATCAM topmark; isolated danger black and red with two spheres; safe water red and white with a sphere; white lights on the last three. Special marks aren't checked, since many special-purpose aids aren't IALA special marks. |

On the NOAA ENC corpus (7,184 cells) these checks report one finding: a
light with both ORIENT and sector limits (1790a). 1684 reports 17 marks in
no C_AGGR (10 cells) and 1729 reports 9 (6 cells: black port-hand buoys
under IALA B, and lateral beacons with yellow or white lights).

The §3.4 Error checks that cite logical consistency rather than a UOC
clause:

| Rule IDs | Checks |
|----------|--------|
| `S58-1672`, `S58-1785` | A point doesn't lie in an area of its own class with the same attributes (LNDARE, OBSTRN and WRECKS exempt); only a windmill or windmotor is wingless (CONDTN 4). |
| `S58-1783a`, `S58-1783b`, `S58-1809a` | An area that covers and uncovers doesn't overlap a DEPARE with DRVAL1 ≥ 0, nor an awash one a DEPARE with DRVAL1 > 0; where a DEPARE dries (DRVAL2 ≤ 0), the vertical datum (M_VDAT, else VDAT) isn't the sounding datum (M_SDAT, else SDAT). |
| `S58-1787`, `S58-1793`, `S58-1794`, `S58-1810` | A NAVLNE and RECTRC on the same edge have the same or reciprocal ORIENT; not every light of one master is restricted or obscured (LITVIS 6, 7); a directional light isn't on a buoy, light float, light vessel or mooring buoy; an all-round light on land of 10 NM or more (not aero, air obstruction or Morse) has a structure or other aid at its position. |

1810 counts any aid structure or equipment class at the light's position,
and a light that is a slave already has its structure. On the NOAA ENC
corpus (7,184 cells) most findings are 1809a: about 7,200 drying DEPAREs
(DRVAL2 ≤ 0) in 570 cells whose vertical and sounding datums are the same,
mostly Great Lakes and inland cells on one low water datum, where S-58
expects no intertidal area. 1783a reports 106 areas that cover and uncover
over a DEPARE starting at 0 m, and 1783b one.

The §3.1 and §3.2 Warning checks:

| Rule IDs | Checks |
|----------|--------|
| `S58-19`, `S58-71a`, `S58-515`, `S58-571` | An area's edge on the data limit (an M_COVR CATCOV 1 edge no other such M_COVR uses) has USAG 3, and USAG 3 edges have MASK 255; an area away from the coverage boundary doesn't mask every edge; edge vertices are at least 0.3 mm apart at the compilation scale. |
| `S58-40`, `S58-45a`, `S58-45b`, `S58-548c` | Two lines of one class and attributes meeting end to end at a two-edge node are one feature; a line shares no edge with another of its class (for BERTHS, CBLOHD, CBLSUB, CONVYR, DWRTCL, FERYRT, MARCUL, MORFAC, NAVLNE, PIPSOL, RCRTCL and RECTRC, one with the same attributes); M_COVRs with the same attributes don't share a boundary. |
| `S58-43`, `S58-44a`–`S58-44d` | A DEPCNT runs between two Group 1 areas unless it lies in an UNSARE or DRGARE; a DEPARE's DRVAL1 and DRVAL2 are contour values in the cell, shallower than all contours (DRVAL1) or the deepest DRVAL2, or, for an isolated shallow or deep area, its shallowest or deepest sounding. |
| `S58-51a`, `S58-51b`, `S58-55`, `S58-58`–`S58-60`, `S58-62` | A COALNE doesn't run along a line SLCONS or a dry area SLCONS on land; a point or line LNDARE isn't on land outside inland waters; a line SBDARE or OBSTRN doesn't run along an area of its class; a CBLSUB doesn't run into land; a pontoon, hulk or floating dock edge shared with a coastline or shoreline construction is also a LNDARE edge. |
| `S58-54b`, `S58-54c`, `S58-64`, `S58-65` | A DAYMAR that isn't a slave, and a BUISGL or CRANES, stand on a supporting object; an ACHARE (not CATACH 8) doesn't lie in or overlap an area with RESTRN 1; coincident lights in use with the same character don't have overlapping sectors. |
| `S58-73a`, `S58-73b`, `S58-83`, `S58-503` | No attribute value starts or ends with a space, and no list value contains one; no two nodes are at one position; FOIDs are unique. |
| `S58-521a`–`S58-521d`, `S58-543b`, `S58-543e`, `S58-543f`, `S58-562` | OBJNAM, INFORM, PILDST and TXTDSC differ from their national twins; a TS_TSP station identifier is letters and digits, its stream orientations whole numbers from 0 to 360 and its rates 0.0 to 20.0; a NEWOBJ's INFORM starts with its CLSNAM and contains its CLSDEF. |

571 reports one finding per cell, with the number of edges and the first.
40 skips a node where three or more edges meet. On the NOAA ENC corpus
(7,184 cells) these checks report about 45,000 findings. Most are 40: about
30,700 pairs of DEPCNT or COALNE split at a plain node in 2,597 cells. 571
fires in 6,881 cells, 44a–44d about 4,900 times (most often a DRVAL2 that
isn't a contour value), 43 1,442 times, 65 932 times (mostly a range light
and its intensified twin, or seasonal lights with different periods) and
71a 179 times on M_QUAL that mask every edge. The other checks report 84
findings between them, and 51a, 51b, 54b, 54c, 58–60, 62, 73a, 73b, 83,
515, 521a–521d, 543b, 543e, 543f, 548c and 562 report none.

The §3.4 Warning checks on S-57 UOC §2 to §5, and 1500a and 1500b:

| Rule IDs | Checks |
|----------|--------|
| `S58-1516`, `S58-1524`, `S58-1542`, `S58-1548`, `S58-1551b`, `S58-1589`, `S58-1765a`, `S58-1765b` | A periodic feature (STATUS 5) has PERSTA or PEREND; an M_QUAL with DRVAL1 lies on a SWPARE; a node or edge doesn't repeat the POSACC of its M_ACCY; SORIND comes with SORDAT, and CONDTN 1, 3 or 5 with SORDAT; M_CSCL doesn't cover exactly the data coverage; M_QUAL and M_ACCY together cover it and don't overlap. |
| `S58-1500a`, `S58-1500b`, `S58-1563`, `S58-1590`, `S58-1599a`, `S58-1599b`, `S58-1630`, `S58-1805`, `S58-1808` | A CBLARE or SBDARE doesn't lie on land; inland water that reaches no DEPARE or DRGARE lies on LNDARE or UNSARE; an LNDRGN touches a LNDARE; RAPIDS and WATFAL lie on a RIVERS and on LNDARE or UNSARE; inland water areas don't overlap a BUAARE; an area SMCFAC doesn't overlap DEPARE, DRGARE or UNSARE; land doesn't overlap an M_QUAL whose CATZOC isn't 6. |
| `S58-1577`, `S58-1581`, `S58-1602`, `S58-1609` | A DOCARE, LOKBSN, LAKARE or CANALS doesn't have the geometry of a SEAARE. |
| `S58-1592`, `S58-1595`, `S58-1604`, `S58-1606`, `S58-1607a`, `S58-1607b` | A COALNE along a marsh, salt pan, glacier or mangrove area has the matching CATCOA (marsh edges also QUAPOS 4); a cliff SLOTOP doesn't run along a COALNE; a mangrove VEGATN's nodes and edges are QUAPOS 4. |
| `S58-1614`, `S58-1625` | A TUNNEL covers only DEPARE, DEPCNT, DRGARE and LNDARE; an AIRARE or RUNWAY isn't in a C_AGGR. |
| `S58-1644`, `S58-1646`, `S58-1767`, `S58-1770a`–`S58-1770c`, `S58-1771`, `S58-1779` | A DEPARE edge on the data limit carries no line feature; DRGARE and DEPARE (not isolated shallow) depth ranges aren't empty; a drying area's boundary has a 0 m DEPCNT; a SOUNDG with EXPSOU 3 is deeper than its area's DRVAL2 (DRVAL1 for a DRGARE without DRVAL2); a DEPCNT between two DEPAREs has the smaller DRVAL2. |

1563 treats inland water that reaches a DEPARE or DRGARE as navigable and
doesn't check it. 1516 asks for PERSTA or PEREND on every Group 2 feature
with STATUS 5.
On the NOAA ENC corpus (7,184 cells) these checks report about 11,500
findings: 1607b 4,089 (mangrove VEGATN edges without QUAPOS 4, 324 cells),
1767 3,752 (in 30 cells), 1516 3,438 (mostly periodic lights without a
period, 546 cells), 1771 141, 1524 35 and 1614 30; the other checks report
33 between them.

The §3.4 Warning checks on S-57 UOC §6 to §12 and logical consistency:

| Rule IDs | Checks |
|----------|--------|
| `S58-1657`, `S58-1663`, `S58-1669`, `S58-1719` | An UWTROC, WRECKS, OBSTRN or MARCUL has a combination of VALSOU, WATLEV, QUASOU and the other table attributes that S-58 lists. "Unknown" and "not present" in the tables both mean no value, and a list value fits when every value is allowed. |
| `S58-1668`, `S58-1670`, `S58-1671`, `S58-1773`, `S58-1786` | An OBSTRN with PRODCT is a wellhead or diffuser; an area WRECKS or OBSTRN has the EXPSOU, QUASOU, SOUACC, VALSOU and WATLEV of the shallowest point danger in it; a line doesn't run along an area of its class with the same attributes; an UWTROC with EXPSOU 2 isn't deeper than its area's DRVAL1; an always-dry area lies on land. |
| `S58-1673b`–`S58-1673e`, `S58-1674`, `S58-1780` | An SBDARE's NATSUR has no leading, trailing or doubled separators, as many separators as a given NATQUA, and no rock over another layer; NATQUA values fit their NATSUR; an SBDARE on drying DEPAREs covers and uncovers. |
| `S58-1682`, `S58-1693`, `S58-1788` | A NAVLNE, or a RECTRC based on fixed marks, is in a C_AGGR, with any RECTRC it shares an edge with; a DWRTPT or DWRTCL in a collection has no OBJNAM. |
| `S58-1702`, `S58-1709`, `S58-1712`, `S58-1799`, `S58-1800` | A cable or pipe not in use has no CATCBL, CATPIP or PRODCT; VERCCL and VERCOP only on opening bridges, VERCLR only on fixed ones. |
| `S58-1722a`, `S58-1722b`, `S58-1724`, `S58-1725`, `S58-1781`, `S58-1803` | Equipment is a slave of a structure or other equipment (a daymark that is a master is the structure), a daymark at a structure's node is its slave, equipment doesn't repeat its structure's OBJNAM, an all-equipment group with a DAYMAR or LIGHTS has one of them as master, a BUISGL or LNDMRK carrying a light has FUNCTN 33, and masters and slaves don't differ in SCAMIN. |
| `S58-1776`, `S58-1778a`, `S58-1778b`, `S58-1807` | SIGGRP fits LITCHR; a directional or moiré light has a sector of 10° or less and has sector limits or ORIENT unless aggregated with a track; floating aids don't lie on land or solid structures. |
| `S58-1784`, `S58-1806`, `S58-1809b` | No node or edge has an empty HORDAT, POSACC or QUAPOS; a CTNARE doesn't share an edge with a DEPCNT; a drying DEPARE isn't on two mean sea level datums. |

1673d skips an SBDARE without NATQUA, which is optional.
On the NOAA ENC corpus (7,184 cells) these checks report about 5,300
findings: 1670 3,625 (area dangers that differ from their shallowest
point, 874 cells), 1780 827, 1682 244, 1806 170, 1722a 148, 1788 74, 1809b
69 (in 2 cells), 1773 61, and 91 from the other checks.

Coverage of S-58 Ed 8.0.0, implemented of live checks:

| Section | Critical | Error | Warning |
|---------|----------|-------|---------|
| §3.1 Data structure | 63 / 63 | 42 / 42 | 26 / 26 |
| §3.2 Product specification | 34 / 34 | 47 / 47 | 12 / 12 |
| §3.3 Exchange set | 14 / 14 | 2 / 2 | 2 / 2 |
| §3.4 Object catalogue | 30 / 32 | 204 / 204 | 73 / 73 |
| §3.5 Attribute values | — | 1 / 1 | — |
| **All** | **141 / 143** | **296 / 296** | **113 / 113** |

The §3.3 row, 94 and 502 count `S58Rules.ExchangeSetRules` (see
[Exchange-set checks](#exchange-set-checks)); 26a, 27, 28, 29, 30, 32–36b,
38, 90b, 90c, 520f, 536 and 540b count the update and encoding packs (see
[Update and encoding checks](#update-and-encoding-checks)); the rest count
`S58Rules.Default`. `S58Rules.CheckCoverage` gives the counts by class, and
`s100 validate --list-checks` prints them with the S-158 packs'.

Not implemented yet:

- 1518a and 1518b (the producing agency and file name against S-62), which
  need the S-62 agency list. The IHO doesn't publish it in a form we can
  read: the S-62 page is gone and the registry's producer code register is
  under maintenance.

### Exchange-set checks

`S58Rules.ExchangeSetRules` holds the S-58 §3.3 exchange-set checks. They run
on an `S58ExchangeSet`: the catalogue (`CATALOG.031`), the files it lists and
where they were found, and each base cell with its update files.
`S58ExchangeSet.Open` reads one from disk: the `ENC_ROOT` folder, its
`CATALOG.031`, or the volume folder above `ENC_ROOT`. A folder with no
catalogue still lists its dataset files, so the update checks run and 1012
reports the missing catalogue. A host that already holds parsed cells can
build an `S58ExchangeSet` from `S58ExchangeSetFile`s instead.

| Rule IDs | Severity | Checks |
|----------|----------|--------|
| `S58-1006`, `S58-1008`, `S58-1010` | Critical | An update has its base cell's lexical levels (`AALL`, `NALL`) and DSID `AGEN`; the features it carries use an agency the base cell uses; a feature it modifies keeps its FOID. |
| `S58-1021a` | Critical | An update file's `UPDN` is its extension. A re-issued base cell (`.000`) keeps its update number. |
| `S58-1012`, `S58-1013`, `S58-1014`, `S58-1017` | Critical | There's a catalogue, in a folder named `ENC_ROOT`, with volume names `VnnXnn`, and its `CATD` fields have the structure S-57 Part 3 §7.4 gives them. Every file it lists is where it says. |
| `S58-1011`, `S58-1015`, `S58-1023` | Critical | Files a feature names in `TXTDSC`, `NTXTDS` or `PICREP` are in the exchange set; text and picture files are named `XXXXXXXX.TXT` or `XXXXXXXX.TIF`, once each; picture files are TIFFs. |
| `S58-1016` | Critical | Each file's CRC is the catalogue's `CRCS`. Leading zeros don't matter. |
| `S58-1024a`, `S58-1024b` | Critical | The catalogue's limits for a base cell are the extent of its `M_COVR` objects (CATCOV 1 and 2, as producers write them), to 1/COMF or 10⁻⁶°, whichever is larger, since producers round the limits to six decimals; an update keeps the base cell's catalogue limits and `M_COVR` extent. |
| `S58-1009`, `S58-1019` | Warning | The catalogue describes only catalogue fields; a feature's `TXTDSC` and `NTXTDS` name different files. |
| `S58-1018`, `S58-1024c` | Error | Data set files are catalogued with `IMPL` `BIN`; an update doesn't move the data coverage (`M_COVR` CATCOV 1) boundary by more than 0.25 mm at the compilation scale. |
| `S58-94`, `S58-502` | Error | An update's FSPC and FSPT fields change the pointers of the feature they modify (§3.1); no dataset file is over 5 MB (§3.2). |

`S58Rules.ValidateExchangeSet` runs these checks, then `S58Rules.Default` on
every base cell with its updates applied, `S58Rules.UpdateFileRules` (531,
533, 534, 539, 1522b and 555b, the checks about a file's own DSID and record
order, and 36a and 36b) on each update file, and the update and encoding
packs below.
Each finding's `DatasetId` is the file's catalogue path. A dataset file that's
there but can't be read gets an `S58-READ` Error. `s100 validate` runs it on
`CATALOG.031` after verifying the CRCs.

### Update and encoding checks

Some S-58 Critical checks can't be run on a parsed cell. Whether an update
instruction is right depends on the cell it applies to, and the parsed
`S57Document` keeps one value per field, so a repeated field is lost. Two
more packs run on what they need:

| Pack | Model | Checks | What they check |
|------|-------|--------|-----------------|
| `S58Rules.UpdateStepRules` | `S58UpdateStep`: an update file and the cell as the updates before it left it | 29, 30, 32, 33, 34, 35 | Each control (`FFPC`, `FSPC`, `VRPC`, `SGCC`) counts the entries its field holds and doesn't run past the record's array (29), at an index inside it (30); each update record names a feature (RCNM 100) or vector (110–130) record the cell holds, or for an insert doesn't (32); its attribute codes are in the catalogue (33); its pointers name records the updated cell holds (34); its `RVER` is 1 for an insert and one on from the cell's record otherwise (35). Several changes to one record in one update are followed in order. |
| `S58Rules.UpdateFileRules` | `S57Document`, an update file read on its own | 36a, 36b | A delete record holds no further fields; an insert or modify record holds something to insert or change. `FOID` doesn't count, since it only identifies the record. |
| `S58Rules.EncodingRules` | `S58EncodedFile`: the field tags of each ISO 8211 record, the DDR's field descriptions, the DSSI record counts and the subfield problems found while reading | 26a, 27, 28, 38, 90b, 90c, 520f, 536, 540b, 555a | Coded subfields hold values S-57 Part 3 allows, and an ENC's DSSI declares no cartographic or face records (26a); the DDR describes each field with S-57's binary ENC formats, each field splits into those subfields, and character subfields are basic text, `YYYYMMDD` dates or real numbers (27); DSSI's record counts match the file (28); an update record doesn't repeat a control field (38); a base file's DDR describes no update control field, and neither describes a field an ENC doesn't use (90b, 90c); ATTF and NATF terminators are at the DSSI lexical level (520f); no record repeats a field (536); every record is a data set, vector or feature record with only the fields an ENC uses (540b); data set records come first, then vector records, then feature records (555a). Arc and curve fields are left to check 23. |

Three Critical checks on the parsed cell sit in `S58Rules.Default`.
`S58-23` reports a vector record that holds an arc or curve (`ARCC`), since
ENC coordinates are `SG2D` or `SG3D` only. `S58-548a` reports a cell whose
`M_COVR` objects (CATCOV 1 and 2 together) leave part of the cell's rectangle
uncovered. A sliver one coordinate unit wide is allowed. `S58-555a` reports
a node after an edge, or a meta or geo feature after a collection. These
are the orders `S58-555b` doesn't cover. Like 555b, it runs on a cell with
`UPDN` 0 and on each update file, where delete records don't count.
`EncodingRules` adds the order of record kinds: data set, vector, feature.
On the NOAA corpus none of the three fires. On the S-101 → S-57 converter's
output for the 32 IHO S-101 test cells, 555a fires once: the cell from
`101AA00DS0006` lists an `M_COVR` after a collection.

`ValidateExchangeSet` walks each cell's updates in order, running
`UpdateStepRules` on each, and stops at the first update that can't be
applied. It runs `EncodingRules` on every dataset file it can read. On the
NOAA ENC corpus (7,184 base cells, 4,775 updates) these checks find nothing.

`S58EncodedFile.Read` is a second, validation-only pass over the file's ISO
8211 encoding with `EncDotNet.Iso8211`; loading a cell doesn't run it, and
the parsed `S57Document` keeps none of it. It keeps the DDR's field
descriptions, the DSSI counts and the counts it makes, and checks each
subfield as it walks the records, keeping only the problems it finds (the
first 20 of each kind per subfield, then a count). Feature records are
counted by their object class's category in the catalogue of the file's
product specification (IHO, inland or AML), with `M_`, `C_` and `$`
acronyms taken as meta, collection and cartographic. Fixed-width fields are
checked at the offsets their DDR formats give; fields with variable-length
subfields are split by `Iso8211FieldReader`. On a 4.8 MB NOAA cell the pass
takes about 30 ms and allocates about 29 MB, the same as reading the field
tags alone did, and keeps 6 MB instead of 10 MB (field tags are interned).

`S58TestDatasetTests` runs the pack on the IHO S-58 Ed 8.0 test datasets and
checks that each implemented check fires on the cell the IHO index names for
it. It reads the base cell and each update file on its own, so the checks on
an update's own records (533, 534) are tested too. A second test opens every
folder in the cell's tree that holds a catalogue or a dataset file as an
`S58ExchangeSet` and checks the §3.3 checks the same way; all 14 index rows
for §3.3 fire. A third reads each index cell's base and update files from
its folder (AA400010's catalogue leaves its update out) and checks the update
and encoding checks; all 9 index rows fire. AA400012, which the index names
for 536 and 540b, has no test case for them. The cells aren't committed:
fetch them with
`tools/s58-checks/fetch-test-datasets.sh`, or set `ENCDOTNET_S58_TESTDATA`. The
test skips without them.

Check 2000 only checks the (attribute, object class) pairs its table lists,
and only the rows with a list of values. A `*` row allows every value S-57
Appendix A defines, including the values Supplement No. 3 added; the
EncDotNet.S57 object catalogue doesn't have all of those (it stops `RESTRN` at
15), so a `*` row passes any value. An
attribute the class doesn't allow at all is check 547, which isn't implemented
yet ([design note](../../docs/design/enc-validation-checks.md)).

To mark findings as expected, pass the ones you expect to `S58Rules.For`. The
reverse translation fills an `S58ExpectedFindings` for you (see
[Reverse translation](#reverse-translation-preview)):

```csharp
var report = S58Rules.For(diagnostics.ExpectedS58Findings).Run(s57);
int expected = report.Counts.Expected;   // S-65 Annex C sanctioned check 2000 errors
```

The report is cached on the processor in
[`EncDotNet.S100.Datasets.Pipelines`](../EncDotNet.S100.Datasets.Pipelines/README.md#validate-s-57-cells).

## Exchange-set integrity verification

`S57ExchangeSetVerification` verifies the integrity of an S-57 or S-63
exchange set (a folder with a `CATALOG.031`). It returns the same
[`ExchangeSetVerificationResult`](../EncDotNet.S100.ExchangeSets/README.md)
as S-100 exchange-set verification, so `s100 validate` reports both the same
way.

```csharp
using EncDotNet.S100.Datasets.S57;
using EncDotNet.S100.ExchangeSets;

ExchangeSetVerificationResult result =
    await S57ExchangeSetVerification.VerifyAsync("path/to/exchange-set");

bool intact = result.IntegrityVerified;   // no CRC mismatches or missing files
bool signed = result.AllValid;            // every file signature is valid
```

The upstream S-57 verifier (`EncDotNet.S57` 0.5.0 or later) works on a
directory (`CATALOG.031` and the files it lists), while the S-100 verifier
works on an `IAssetSource`. So this is an adapter that maps the result, not a
shared interface.

How the result is mapped:

- Outcomes are mapped by name, from `S57VerificationOutcome` to
  [`VerificationOutcome`](../EncDotNet.S100.ExchangeSets/README.md). The two
  enums have the same members; mapping by name means a future difference fails
  with an error instead of mapping to the wrong value.
- The signature outcome (`Outcome`) and the checksum outcome
  (`ChecksumOutcome`) are kept separately.
- S-57 integrity uses a CRC-32 (from `CATALOG.031`), not the SHA-256 digest of
  the S-100 model. The CRC values are in `FileVerificationResult.Detail`, and
  `ComputedSha256` is `null`.
- The verdict follows S-100. `NoChecksum` and `NotSigned` don't fail: an
  unsigned set that's intact has `IntegrityVerified == true` and
  `AllValid == false`. Only `ChecksumMismatch`, `FileMissing`, `Error` and
  invalid signatures fail integrity. This matches the upstream S-57
  `AllValid`.
- S-63 signatures aren't checked yet: the upstream verifier has only a seam
  for them (`IS63SignatureVerifier`). So `VerifyAsync` reports each file's
  signature as `SignatureNotChecked`, not `NotSigned`, because the set may be
  signed; `SignaturesNotChecked` is `true`. CRC checking works.

## Exchange-set cell enumeration

`S57ExchangeSetCatalog` reads a `CATALOG.031` (with `EncDotNet.S57`'s
`S57CatalogReader`) and groups the catalogued files into base cells, each with
its updates from the same set and, if known, its extent:

```csharp
using EncDotNet.S100.Datasets.S57;

IReadOnlyList<S57ExchangeSetCell> cells =
    S57ExchangeSetCatalog.ReadBaseCells("path/to/exchange-set");

foreach (S57ExchangeSetCell cell in cells)
{
    Console.WriteLine(cell.RelativePath);          // the .000 base cell
    foreach (string update in cell.UpdateRelativePaths)
        Console.WriteLine($"  {update}");          // .001, .002, … in order
    // cell.BoundingBox is the EPSG:4326 extent, or null.
}

var union = S57ExchangeSetCatalog.UnionBoundingBox(cells);
```

Files are grouped by their 8-character cell name. The `.000` file is the base,
and `.001`, `.002`, … are its updates in the order they apply. Other entries
(`.TXT` files, certificates, the catalogue itself) are ignored, and update files
with no matching base are skipped. Paths use the platform's separators.
`SelectBaseCells(S57Catalog)` does the grouping on a catalogue you've already
read, which is useful in tests.

The viewer uses this with a `FileSystemAssetSource` rooted at the exchange set,
so each cell goes through the same `S57DatasetProcessor` as a single `.000`
file, with its updates applied before translation. Like the verification
adapter, this adapts the directory-based S-57 model rather than sharing an
interface.

## Reverse translation (preview)

`S101ToS57Translator` translates an `S101Document` back into an S-57
`EncDotNet.S57.S57Document`, following S-65 Annex C (*S-101 to S-57 ENC
Conversion Guidance*, Ed 1.0.0). Its main use today is as a round-trip check of
the forward translation, not as a producer of S-57 cells for distribution:
Annex C expects the producer to clean up the output by hand. To convert a
dataset from the command line, with `s100 s101 convert --to s57`, see
[Converting S-101 to S-57](../../docs/s101-to-s57.md).

```csharp
var s101 = new S57ToS101Translator().Translate(S57Dataset.Open("cell.000"));

var diagnostics = new S101ToS57TranslationDiagnostics();
var options = new S101ToS57TranslationOptions { InformSeparator = "; ", NationalLanguage = "fra" };
EncDotNet.S57.S57Document s57 = new S101ToS57Translator(options).Translate(s101, diagnostics);

// Encode it as an S-57 Edition 3.1 base cell (EncDotNet.S57 0.9.0 or later).
EncDotNet.S57.S57DocumentWriter.WriteToFile("cell.000", s57);
```

What it covers:

- **The general rules (Annex C §2).** A multi-valued enumeration joins with
  commas on an S-57 List attribute and keeps its first value on an Enumerated
  one. A mandatory S-57 attribute with no source value is written empty.
  Booleans become enumerations (`radarConspicuous` → `CONRAD` 1/2). Truncated
  dates lose their trailing dashes. Time, URI and URN attributes and Text
  Placement are dropped. `featureName` becomes `OBJNAM`/`NOBJNM` by
  `nameUsage`. `fileReference` becomes `TXTDSC`/`NTXTDS` by language, and only
  the first `pictorialRepresentation` is kept as `PICREP`. Text from
  `information`, Nautical Information and `multiplicityOfFeatures` (or, in
  S-101 2.1.0, `numberOfFeatures`) folds into `INFORM`/`NINFOM`.
- **S-101 editions.** Annex C is written against S-101 2.0.0. Cells of 2.0.0
  and 2.1.0 both convert: the attribute structure is read with every bundled
  feature catalogue edition, and the classes FC 2.1.0 renamed
  (`HighConfidenceDepthArea`, `CollisionRegulations`) use the rules for their
  2.0.0 names (`SweptArea`, `CollisionRegulationsLimit`).
- **Meta features (§3).** Data Coverage becomes `M_COVR` with `CATCOV` 1, and
  `CATCOV` 2 objects fill the rest of the bounding box so that the `M_COVR`
  objects tile it without overlap. Adjoining coverages merge into one
  `CATCOV` 1 object. The largest optimum display scale becomes the
  compilation scale (`DSPM` `CSCL`), and a coverage at another scale gets an
  `M_CSCL`. A single `SoundingDatum` or `VerticalDatumOfData` feature gives the
  dataset parameters (`DSPM` `SDAT`/`VDAT`) and isn't converted. With
  several, `SDAT` is the datum of the dataset's vertical CRS (CSID `VDAT`,
  S-101 §5.3), as §3.9 says, and only the features with another datum
  become `M_SDAT`. With no `SoundingDatum` feature, `SDAT` is the vertical
  CRS datum alone. `VDAT` has no dataset-level source, because the vertical
  CRS covers sounding depths only (S-101 §5.1), so with several
  `VerticalDatumOfData` features it's the commonest one (the "default"
  §3.10 allows) and the rest become `M_VDAT`. When nothing states a datum the
  subfield is written as 0 and `DatumsNotStated` reports it, for the
  producer to set (S-58 checks 1510a and 1504a). Update Information is
  dropped.
- **Feature and attribute classes (§4–§30).** The rules (`S101ToS57Rules`)
  invert the forward mapping, with an Annex C override layer, and cite an
  Annex C clause each. The override layer holds the classes S-57 → S-101
  never produces, the class changes Annex C makes by attribute value
  (`S101ToS57FeatureRule.Redirects`, e.g. `categoryOfLandmark` 26 → `BRIDGE`,
  a radar-conspicuous `Pile` → `BCNSPP`), the objects it adds
  (`Companions`, e.g. a `PILPNT` for a structure in the water), and the
  enumeration differences of Table A-2: value remaps, and values S-57 lacks
  folding into `INFORM` as text (`S101ToS57AttributeRule.InformText`). The
  attributes each feature clause says are not converted on its class are
  generated from Annex C (`tools/annexc-clauses`).
- **Information types (§24).** Nautical Information and Contact Details fold
  into the feature (`INFORM`, `CALSGN`, `COMCHA`, …); Service Hours and
  Non-standard Working Day are dropped.
- **Structural inverses.** A `Bridge` with spans becomes one `BRIDGE` per
  `SpanFixed`/`SpanOpening`, each carrying the bridge's attributes and the
  span's clearances; one span keeps the bridge's FOID, several are tied by a
  `C_AGGR` (§6.6–§6.8). Range systems, traffic separation schemes, routes,
  fairway systems, island groups and mooring trots become `C_AGGR` (§25), and
  the aids-to-navigation and fairway-auxiliary associations `C_ASSO`.
  Structure/Equipment becomes master and slave feature pointers (§18.2). A
  `LightSectored` becomes one `LIGHTS` per sector (§19.3), a `topmark` a slave
  `TOPMAR` (§18.1), and `surfaceCharacteristics` positional
  `NATSUR`/`NATQUA` lists, with `/` before an underlying layer (§12.1).
- **Geometry and topology.** Points become isolated nodes, and S-101 curves
  become shared edges between connected nodes. Where S-57 doesn't allow the
  S-101 primitive (Table 2-1), a curve becomes an area 0.3 mm wide at the
  compilation scale and a surface becomes a point inside it. The S-101 skin of
  the earth is cut around `FLODOC`, `HULKES` and `PONTON` areas, which are
  skin of the earth in S-57 (§2.5.1.1). Both that cut and the `M_COVR`
  tiling node the edges involved (snap-rounded to the coordinate grid) and
  split each edge for every object that shares it, so the topology stays
  chain-node. `S57TopologyCheck` checks the result: every edge ends at
  connected nodes, every area closes, the skin of the earth has no gaps or
  overlaps, and `M_COVR` tiles its bounding box.
- **S-58 check 2000.** A list or enumerated value the S-58 check 2000 table
  doesn't allow on the S-57 object class is dropped
  (`S101ToS57TranslationDiagnostics.Check2000Dropped`), unless the Annex C
  clause for the source feature type tells producers to keep it and ignore the
  check 2000 error, as §6.14 does for `status` on a Railway. Those values are
  kept and listed in `ExpectedS58Findings`, so
  `S58Rules.For(diagnostics.ExpectedS58Findings)` reports them as expected,
  with `ExpectedBy` set to the clause. The clauses are generated from Annex C
  (`S101ToS57AnnexCCheck2000`, `tools/annexc-clauses`).
- **Feature identifiers (§2.5.6).** An object converted one to one keeps its
  S-101 FOID; further objects from the same feature take the next free
  subdivision.
- **A writable base cell.** Every record is an `Insert` at version 1. `DSID`
  and `DSPM` describe a new ENC base cell (`EN`, S-57 Edition 3.1, chain-node,
  WGS 84, metres). The compilation scale is set as above (from
  `maximumDisplayScale` where no coverage has an optimum display scale), the
  intended usage comes from the cell name, and the
  producing agency is the commonest feature agency. `COMF` is the S-101 `CMFX`
  (Y is rescaled when `CMFY` differs) and `SOMF` the `CMFZ`. `ATTF` and `NATF`
  get the lowest lexical level that encodes their text. An `OBJNAM`, `INFORM`
  or `TXTDSC` outside ISO 8859-1 moves to its national counterpart, which can
  be UCS-2 (`NALL` 2).

`S101ToS57TranslationOptions` holds the choices Annex C leaves to the
converter: the `INFORM` separator, the 300-character policy, the preferred
national language, what to do with a name that has no `nameUsage`, and whether
to make the optional `INFORM` conversions. `S101ToS57TranslationDiagnostics`
counts the features read and written, and the features and attributes dropped
by rule (with the clause). It also counts the values folded into `INFORM`, the
values truncated to the first, the mandatory attributes written empty, and the
classes and attributes with no rule, the values moved to `NATF`, and the
text no lexical level can encode, and the values dropped for S-58 check 2000.

Not covered: spatial-record attributes from Spatial Quality (`QUAPOS`, and
`POSACC`/`SOUACC` on vector records, §24.5), because `S101Document` doesn't
read spatial-to-information associations; the optional `M_QUAL` `CATZOC` 4/5
fill (§3.8); and the S-401 product.

The opt-in round-trip test `S57RoundTripCorpusTests` runs S-57 → S-101 → S-57
over a folder of cells (`ENCDOTNET_S57_CORPUS`). It writes each result with
`S57DocumentWriter` and reads it back with `S57DocumentReader`, then sorts each
difference from the source as an expected loss, an expected restructure,
unexplained or a reverse bug, in a JSON report. The report also lists the cells
the writer rejected and any field that changed between writing and reading
back. It compares areas as polygons as well as attributes, and runs
`S57TopologyCheck` on both cells: a topology issue the result has and the
source doesn't is counted as a reverse bug. It fails on an S-58 check 2000
finding on the result that the source cell doesn't have and Annex C doesn't
sanction.

### Annex C coverage

Every clause of Annex C §3–§30, with the rule that converts it or the reason
it's dropped (`S101ToS57Coverage.Clauses`; a test keeps this table current):

<!-- annex-c-coverage:start -->
<details>
<summary>Feature types and general clauses (§3–§23): 218 clauses</summary>

| Clause | S-101 | Treatment | S-57 |
|---|---|---|---|
| 3.1 | horizontal uncertainty | assembled | POSACC from horizontalPositionUncertainty; QUAPOS on spatial records isn't read (§24.5) |
| 3.2 | vertical uncertainty | assembled | SOUACC from verticalUncertainty |
| 3.3 | hierarchy of metadata | general | no conversion |
| 3.4 | QualityOfNonBathymetricData | rule | M_ACCY |
| 3.5 | DataCoverage | rule | M_COVR |
| 3.6 | NavigationalSystemOfMarks | rule | M_NSYS |
| 3.7 | LocalDirectionOfBuoyage | rule | M_NSYS |
| 3.8 | QualityOfBathymetricData | rule | M_QUAL |
| 3.9 | SoundingDatum | structural | DSPM SDAT from a single feature or the vertical CRS datum, M_SDAT for features with another datum (§3.9) |
| 3.10 | VerticalDatumOfData | structural | DSPM VDAT from a single feature or the commonest datum, M_VDAT for the others (§3.10) |
| 3.11 | QualityOfSurvey | rule | M_SREL |
| 3.12 | UpdateInformation | dropped | not converted (§3.12) |
| 4.1 | MagneticVariation | rule | MAGVAR |
| 4.2 | LocalMagneticAnomaly | rule | LOCMAG |
| 5.1 | cliffs | general | guidance; the features convert by their own clauses |
| 5.2 | cuttings and embankments | general | guidance; the features convert by their own clauses |
| 5.3 | Coastline | rule | COALNE |
| 5.4 | LandArea | rule | LNDARE |
| 5.5 | IslandGroup | rule | C_AGGR |
| 5.6 | LandElevation | rule | LNDELV |
| 5.7 | River | rule | RIVERS |
| 5.8 | Rapids | rule | RAPIDS |
| 5.9 | Waterfall | rule | WATFAL |
| 5.10 | Lake | rule | LAKARE; RIVERS when status 5 |
| 5.11 | LandRegion | rule | LNDRGN; a curve is dropped |
| 5.12 | Vegetation | rule | VEGATN |
| 5.13 | IceArea | rule | ICEARE |
| 5.14 | SlopingGround | rule | SLOGRD |
| 5.15 | SlopeTopline | rule | SLOTOP |
| 5.16 | Tideway | rule | TIDEWY |
| 6.1 | BuiltUpArea | rule | BUAARE |
| 6.2 | Building | rule | BUISGL; plus PILPNT when inTheWater, point |
| 6.3 | AirportAirfield | rule | AIRARE |
| 6.4 | Runway | rule | RUNWAY |
| 6.5 | Helipad | rule | RUNWAY CATRUN 2; plus LNDMRK when point |
| 6.6 | Bridge | structural | BRIDGE, one per span when it has spans, tied by C_AGGR (§6.6) |
| 6.7 | SpanFixed | rule | BRIDGE |
| 6.8 | SpanOpening | rule | BRIDGE |
| 6.9 | Conveyor | rule | CONVYR |
| 6.10 | CableOverhead | rule | CBLOHD |
| 6.11 | PipelineOverhead | rule | PIPOHD |
| 6.12 | PylonBridgeSupport | rule | PYLONS |
| 6.13 | FenceWall | rule | FNCLNE |
| 6.14 | Railway | rule | RAILWY |
| 6.15 | Road | rule | ROADWY |
| 6.16 | Tunnel | rule | TUNNEL |
| 7.1 | landmark encoding combinations | general | guidance; the features convert by their own clauses |
| 7.2 | Landmark | rule | LNDMRK; CTRPNT when categoryOfLandmark 22 or categoryOfLandmark 23; BRIDGE when categoryOfLandmark 26; DAMCON when categoryOfLandmark 27; plus PILPNT when inTheWater, point |
| 7.3 | SiloTank | rule | SILTNK; plus PILPNT when inTheWater, point |
| 7.4 | WindTurbine | rule | LNDMRK CATLMK 19, CONVIS 2; plus PILPNT when inTheWater, point |
| 7.5 | FortifiedStructure | rule | FORSTC; plus PILPNT when inTheWater, point |
| 7.6 | ProductionStorageArea | rule | PRDARE |
| 8.1 | works in progress | general | guidance; the features convert by their own clauses |
| 8.2 | Checkpoint | rule | CHKPNT |
| 8.3 | Hulk | rule | HULKES |
| 8.4 | Pile | rule | PILPNT; CTNARE when categoryOfPile 5, area; MORFAC when line/area or categoryOfPile 8; BCNSPP when radarConspicuous, point |
| 8.5 | Dyke | rule | DYKCON |
| 8.6 | ShorelineConstruction | rule | SLCONS; MORFAC when categoryOfShorelineConstruction 23 |
| 8.7 | StructureOverNavigableWater | rule | BUISGL; plus HRBFAC when categoryOfStructure 2 |
| 8.8 | Causeway | rule | CAUSWY |
| 8.9 | Canal | rule | CANALS |
| 8.10 | DistanceMark | rule | DISMAR |
| 8.11 | Gate | rule | GATCON |
| 8.12 | Dam | rule | DAMCON |
| 8.13 | Crane | rule | CRANES; plus PILPNT when inTheWater, point |
| 8.14 | Berth | rule | BERTHS |
| 8.15 | Dolphin | rule | MORFAC |
| 8.16 | Bollard | rule | MORFAC CATMOR 3 |
| 8.17 | DryDock | rule | DRYDOC |
| 8.18 | FloatingDock | rule | FLODOC |
| 8.19 | Pontoon | rule | PONTON |
| 8.20 | DockArea | rule | DOCARE |
| 8.21 | Gridiron | rule | GRIDRN |
| 8.22 | LockBasin | rule | LOKBSN |
| 8.23 | MooringTrot | rule | C_AGGR |
| 9.1 | SeaAreaNamedWaterArea | rule | SEAARE |
| 10.1 | tidal data | general | guidance; the features convert by their own clauses |
| 10.2 | TidalStreamFloodEbb | rule | TS_FEB |
| 10.3 | CurrentNonGravitational | rule | CURENT |
| 10.4 | WaterTurbulence | rule | WATTUR |
| 10.5 | TidalStreamPanelData | rule | TS_PAD |
| 11.1 | generalisation of depth portrayal | general | no conversion |
| 11.2 | representation of depth | general | no conversion |
| 11.3 | Sounding | rule | SOUNDG |
| 11.4 | DredgedArea | rule | DRGARE |
| 11.5 | SweptArea | rule | SWPARE |
| 11.6 | DepthContour | rule | DEPCNT |
| 11.7 | DepthArea | rule | DEPARE |
| 11.8 | DepthNoBottomFound | rule | SOUNDG QUASOU 5 |
| 11.9 | areas with inadequate depth information | general | guidance; the features convert by their own clauses |
| 11.10 | UnsurveyedArea | rule | UNSARE |
| 12.1 | SeabedArea | rule | SBDARE |
| 12.2 | WeedKelp | rule | WEDKLP |
| 12.3 | Seagrass | rule | WEDKLP CATWED 3 |
| 12.4 | Sandwave | rule | SNDWAV |
| 12.5 | Spring | rule | SPRING |
| 13.1 | danger lines | general | guidance; the features convert by their own clauses |
| 13.3 | doubtful dangers | general | guidance; the features convert by their own clauses |
| 13.4 | UnderwaterAwashRock | rule | UWTROC |
| 13.5 | Wreck | rule | WRECKS |
| 13.6 | Obstruction | rule | OBSTRN; VEGATN when categoryOfObstruction 23, area |
| 13.7 | FoulGround | rule | OBSTRN CATOBS 7, WATLEV 3 |
| 13.8 | DiscolouredWater | rule | CTNARE "Discoloured water" |
| 13.9 | FishingFacility | rule | FSHFAC |
| 13.10 | MarineFarmCulture | rule | MARCUL |
| 14.1 | OffshorePlatform | rule | OFSPLF; plus LNDMRK when flareStack |
| 14.2 | CableSubmarine | rule | CBLSUB; MORFAC when categoryOfCable 9 |
| 14.3 | CableArea | rule | CBLARE |
| 14.4 | PipelineSubmarineOnLand | rule | PIPSOL |
| 14.5 | SubmarinePipelineArea | rule | PIPARE |
| 14.6 | OffshoreProductionArea | rule | OSPARE |
| 15.2 | traffic lanes | general | guidance; the features convert by their own clauses |
| 15.3 | traffic separation schemes | general | guidance; the features convert by their own clauses |
| 15.4 | NavigationLine | rule | NAVLNE |
| 15.5 | RecommendedTrack | rule | RECTRC |
| 15.6 | RangeSystem | rule | C_AGGR |
| 15.7 | Fairway | rule | FAIRWY |
| 15.8 | FairwaySystem | rule | C_AGGR |
| 15.9 | RecommendedRouteCentreline | rule | RCRTCL |
| 15.10 | TwoWayRoutePart | rule | TWRTPT |
| 15.11 | TwoWayRoute | rule | C_AGGR |
| 15.12 | RecommendedTrafficLanePart | rule | RCTLPT |
| 15.13 | DeepWaterRouteCentreline | rule | DWRTCL |
| 15.14 | DeepWaterRoutePart | rule | DWRTPT |
| 15.15 | DeepWaterRoute | rule | C_AGGR |
| 15.16 | InshoreTrafficZone | rule | ISTZNE |
| 15.17 | PrecautionaryArea | rule | PRCARE |
| 15.18 | TrafficSeparationSchemeLanePart | rule | TSSLPT |
| 15.19 | SeparationZoneOrLine | rule | TSEZNE; TSELNE when line |
| 15.20 | TrafficSeparationSchemeBoundary | rule | TSSBND |
| 15.21 | TrafficSeparationSchemeCrossing | rule | TSSCRS |
| 15.22 | TrafficSeparationSchemeRoundabout | rule | TSSRON |
| 15.23 | TrafficSeparationScheme | rule | C_AGGR |
| 15.24 | ArchipelagicSeaLaneArea | rule | ARCSLN |
| 15.25 | ArchipelagicSeaLaneAxis | rule | ASLXIS |
| 15.26 | ArchipelagicSeaLane | rule | C_AGGR |
| 15.27 | RadioCallingInPoint | rule | RDOCAL |
| 15.28 | FerryRoute | rule | FERYRT |
| 15.29 | RadarLine | rule | RADLNE |
| 15.30 | RadarRange | rule | RADRNG |
| 15.31 | RadarStation | rule | RADSTA |
| 16.1 | boundaries and limits | general | guidance; the features convert by their own clauses |
| 16.2 | maritime jurisdiction areas | structural | a CTNARE "In dispute" for a disputed area; curves widened to areas |
| 16.3 | AnchorageArea | rule | ACHARE |
| 16.4 | MooringArea | rule | ACHARE |
| 16.5 | AnchorBerth | rule | ACHBRT |
| 16.6 | SeaplaneLandingArea | rule | SPLARE |
| 16.7 | DumpingGround | rule | DMPGRD |
| 16.8 | MilitaryPracticeArea | rule | MIPARE |
| 16.9 | AdministrationArea | rule | ADMARE; plus CTNARE when inDispute; a curve becomes a 0.3 mm area |
| 16.10 | CargoTranshipmentArea | rule | CTSARE |
| 16.11 | CautionArea | rule | CTNARE |
| 16.12 | InformationArea | rule | M_NPUB |
| 16.13 | ContiguousZone | rule | CONZNE; plus CTNARE when inDispute; a curve becomes a 0.3 mm area |
| 16.14 | ContinentalShelfArea | rule | COSARE; plus CTNARE when inDispute; a curve becomes a 0.3 mm area |
| 16.15 | CustomZone | rule | CUSZNE; plus CTNARE when inDispute |
| 16.16 | ExclusiveEconomicZone | rule | EXEZNE; plus CTNARE when inDispute; a curve becomes a 0.3 mm area |
| 16.17 | FisheryZone | rule | FSHZNE; plus CTNARE when inDispute |
| 16.18 | FishingGround | rule | FSHGRD |
| 16.19 | FreePortArea | rule | FRPARE |
| 16.20 | HarbourAreaAdministrative | rule | HRBARE |
| 16.21 | LogPond | rule | LOGPON |
| 16.22 | OilBarrier | rule | OILBAR |
| 16.23 | StraightTerritorialSeaBaseline | rule | STSLNE |
| 16.24 | TerritorialSeaArea | rule | TESARE; plus CTNARE when inDispute; a curve becomes a 0.3 mm area |
| 16.25 | SubmarineTransitLane | rule | SUBTLN |
| 16.26 | PilotageDistrict | rule | ADMARE JRSDTN 3 |
| 16.27 | CollisionRegulationsLimit | rule | CTNARE "Collision regulations limit"; a curve becomes a 0.3 mm area |
| 16.28 | MarinePollutionRegulationsArea | rule | ADMARE JRSDTN 3 |
| 17.1 | minefields | general | guidance; RESARE by §17.8 |
| 17.2 | degaussing ranges | general | guidance; RESARE by §17.8 |
| 17.3 | nature reserves | general | guidance; RESARE by §17.8 |
| 17.4 | speed limits | assembled | INFORM "Speed limit is n units" (vesselSpeedLimit) |
| 17.5 | anchoring restricted | general | guidance; RESARE by §17.8 |
| 17.6 | areas to be avoided | general | guidance; RESARE by §17.8 |
| 17.7 | environmentally sensitive sea areas | general | guidance; RESARE by §17.8 |
| 17.8 | RestrictedArea | rule | RESARE |
| 18.1 | parts of navigational aids | assembled | topmark → TOPMAR, light sectors → LIGHTS |
| 18.2 | relationships | structural | Structure/Equipment → master and slaves (FFPT) |
| 18.3 | buoyage systems | general | M_NSYS by §3.6 / §3.7 |
| 19.1 | lights | general | guidance; the light classes convert by their own clauses |
| 19.2 | LightAllAround | rule | LIGHTS |
| 19.3 | LightSectored | rule | LIGHTS |
| 19.4 | LightFogDetector | rule | LIGHTS CATLIT 7 |
| 19.5 | LightAirObstruction | rule | LIGHTS CATLIT 6 |
| 20.1 | LateralBuoy | rule | BOYLAT |
| 20.2 | CardinalBuoy | rule | BOYCAR |
| 20.3 | IsolatedDangerBuoy | rule | BOYISD |
| 20.4 | SafeWaterBuoy | rule | BOYSAW |
| 20.5 | SpecialPurposeGeneralBuoy | rule | BOYSPP |
| 20.6 | EmergencyWreckMarkingBuoy | rule | BOYSPP CATSPM 27 |
| 20.7 | InstallationBuoy | rule | BOYINB |
| 20.8 | MooringBuoy | rule | MORFAC CATMOR 7; SMCFAC when visitorsMooring |
| 20.9 | LateralBeacon | rule | BCNLAT |
| 20.10 | CardinalBeacon | rule | BCNCAR |
| 20.11 | IsolatedDangerBeacon | rule | BCNISD |
| 20.12 | SafeWaterBeacon | rule | BCNSAW |
| 20.13 | SpecialPurposeGeneralBeacon | rule | BCNSPP |
| 20.14 | Daymark | rule | DAYMAR |
| 20.15 | LightFloat | rule | LITFLT |
| 20.16 | LightVessel | rule | LITVES |
| 20.17 | Retroreflector | rule | RETRFL |
| 20.18 | RadarReflector | rule | RADRFL |
| 20.19 | FogSignal | rule | FOGSIG |
| 21.1 | AIS aids to navigation | general | guidance; §21.2 and §21.3 |
| 21.2 | PhysicalAISAidToNavigation | structural | INFORM text on the structure it equips (§21.2) |
| 21.3 | VirtualAISAidToNavigation | rule | NEWOBJ, its attributes by virtualAISAidToNavigationType |
| 21.4 | RadioStation | rule | RDOSTA |
| 21.5 | RadarTransponderBeacon | rule | RTPBCN |
| 22.1 | PilotBoardingPlace | rule | PILBOP |
| 22.2 | VesselTrafficServiceArea | rule | ADMARE JRSDTN 3 |
| 22.3 | CoastGuardStation | rule | CGUSTA; a surface becomes a point |
| 22.4 | SignalStationWarning | rule | SISTAW; a surface becomes a point |
| 22.5 | SignalStationTraffic | rule | SISTAT; a surface becomes a point |
| 22.6 | RescueStation | rule | RSCSTA; a surface becomes a point |
| 22.7 | HarbourFacility | rule | HRBFAC |
| 22.8 | SmallCraftFacility | rule | SMCFAC |
| 23.1 | TextPlacement | dropped | cartographic features are prohibited in S-57 (§2.5.8.1, §23.1) |

</details>

<details>
<summary>Information types and associations (§24–§25): 26 clauses</summary>

| Clause | S-101 | Treatment | S-57 |
|---|---|---|---|
| 24.1 | ContactDetails | assembled | CALSGN, COMCHA, SIGFRQ and INFORM on the feature |
| 24.2 | ServiceHours | dropped | no S-57 encoding |
| 24.3 | NonStandardWorkingDay | dropped | no S-57 encoding |
| 24.4 | NauticalInformation | assembled | INFORM / NINFOM, TXTDSC / NTXTDS, PICREP on the feature |
| 24.5 | SpatialQuality | dropped | on spatial records, which the S-101 reader doesn't associate (§24.5) |
| 25.1 | AdditionalInformation | assembled | information types fold into the feature's attributes (§24) |
| 25.2 | AidsToNavigationAssociation | structural | C_ASSO of the feature and its aids |
| 25.3 | ASLAggregation | structural | C_AGGR |
| 25.4 | BridgeAggregation | structural | C_AGGR of the bridge's BRIDGE, PYLONS and PONTON objects |
| 25.5 | CautionAreaAssociation | dropped | not converted |
| 25.6 | DeepWaterRouteAggregation | structural | C_AGGR |
| 25.7 | FairwayAggregation | structural | C_AGGR |
| 25.8 | FairwayAuxiliary | structural | C_ASSO of the fairway and its auxiliary features |
| 25.9 | IslandAggregation | structural | C_AGGR |
| 25.10 | MooringTrotAggregation | structural | C_AGGR |
| 25.11 | PilotageDistrictAssociation | structural | C_AGGR of the ADMARE and its PILBOP, which take PILDST / NPLDST |
| 25.12 | QualityOfBathymetricDataComposition | dropped | not converted (§24.5) |
| 25.13 | RangeSystemAggregation | structural | C_AGGR |
| 25.14 | RoofedStructureAggregation | structural | C_AGGR of the PYLONS and BUISGL |
| 25.15 | SpatialAssociation | dropped | not converted (§24.5) |
| 25.16 | StructureEquipment | structural | master and slaves (FFPT) |
| 25.17 | TextAssociation | dropped | not converted (§23.1) |
| 25.18 | TrafficSeparationSchemeAggregation | structural | C_AGGR |
| 25.19 | TwoWayRouteAggregation | structural | C_AGGR |
| 25.20 | UpdateAggregation | dropped | not converted (§3.12) |
| 25.21 | UpdatedInformation | dropped | not converted (§3.12) |

</details>

<details>
<summary>Simple attributes (§27, §28, §30): 235 clauses</summary>

| Clause | S-101 | Treatment | S-57 |
|---|---|---|---|
| 27.1 | basedOnFixedMarks | rule | CATTRK |
| 27.2 | beaconShape | rule | BCNSHP |
| 27.3 | bridgeConstruction | rule | CATBRG on Bridge |
| 27.4 | bridgeFunction | rule | CATBRG on Bridge |
| 27.5 | buildingShape | rule | BUISHP |
| 27.6 | buoyShape | rule | BOYSHP |
| 27.7 | buriedDepth | rule | BURDEP |
| 27.8 | callSign | rule | CALSGN |
| 27.9 | categoryOfAirportAirfield | rule | CATAIR |
| 27.10 | categoryOfAnchorage | rule | CATACH |
| 27.11 | categoryOfBuiltUpArea | rule | CATBUA |
| 27.12 | categoryOfCable | rule | CATCBL |
| 27.13 | categoryOfCanal | rule | CATCAN |
| 27.14 | categoryOfCardinalMark | rule | CATCAM |
| 27.15 | categoryOfCargo | rule | INFORM text for some values |
| 27.16 | categoryOfCheckpoint | rule | CATCHP |
| 27.17 | categoryOfCoastline | rule | CATCOA |
| 27.18 | categoryOfConveyor | rule | CATCON |
| 27.19 | categoryOfCrane | rule | CATCRN |
| 27.20 | categoryOfDam | rule | CATDAM |
| 27.21 | categoryOfDock | rule | CATDOC |
| 27.22 | categoryOfDolphin | rule | CATMOR |
| 27.23 | categoryOfDumpingGround | rule | CATDPG |
| 27.24 | categoryOfFence | rule | CATFNC |
| 27.25 | categoryOfFerry | rule | CATFRY |
| 27.26 | categoryOfFishingFacility | rule | CATFIF |
| 27.27 | categoryOfFogSignal | rule | CATFOG |
| 27.28 | categoryOfFortifiedStructure | rule | CATFOR |
| 27.29 | categoryOfGate | rule | CATGAT |
| 27.30 | categoryOfHarbourFacility | rule | CATHAF |
| 27.31 | categoryOfHulk | rule | CATHLK |
| 27.32 | categoryOfIce | rule | CATICE |
| 27.33 | categoryOfInstallationBuoy | rule | CATINB |
| 27.34 | categoryOfLandRegion | rule | CATLND |
| 27.35 | categoryOfLandmark | rule | CATLMK |
| 27.36 | categoryOfLateralMark | rule | CATLAM |
| 27.37 | categoryOfLight | rule | CATLIT |
| 27.38 | categoryOfMarineFarmCulture | rule | CATMFA |
| 27.39 | categoryOfMilitaryPracticeArea | rule | CATMPA |
| 27.40 | categoryOfMooringArea | rule | CATACH |
| 27.41 | categoryOfNavigationLine | rule | CATNAV |
| 27.42 | categoryOfObstruction | rule | CATOBS |
| 27.43 | categoryOfOffshorePlatform | rule | CATOFP |
| 27.44 | categoryOfOffshoreProductionArea | rule | CATPRA on OffshoreProductionArea |
| 27.45 | categoryOfOilBarrier | rule | CATOLB |
| 27.46 | categoryOfOpeningBridge | rule | CATBRG |
| 27.47 | categoryOfPile | rule | CATPLE |
| 27.48 | categoryOfPilotBoardingPlace | rule | CATPIL |
| 27.49 | categoryOfPipelinePipe | rule | CATPIP |
| 27.50 | categoryOfPreference | dropped | S-101 enhancement (§27.50) |
| 27.51 | categoryOfProductionArea | rule | CATPRA |
| 27.52 | categoryOfPylon | rule | CATPYL |
| 27.53 | categoryOfRadarStation | rule | CATRAS |
| 27.54 | categoryOfRadarTransponderBeacon | rule | CATRTB |
| 27.55 | categoryOfRadioStation | rule | CATROS |
| 27.56 | categoryOfRescueStation | rule | CATRSC |
| 27.57 | categoryOfRestrictedArea | rule | CATREA |
| 27.58 | categoryOfRoad | rule | CATROD |
| 27.59 | categoryOfSchedule | dropped | S-101 enhancement (§27.59) |
| 27.60 | categoryOfSeaArea | rule | CATSEA |
| 27.61 | categoryOfShorelineConstruction | rule | CATSLC |
| 27.62 | categoryOfSignalStationTraffic | rule | CATSIT |
| 27.63 | categoryOfSignalStationWarning | rule | CATSIW |
| 27.64 | categoryOfSiloTank | rule | CATSIL |
| 27.65 | categoryOfSlope | rule | CATSLO |
| 27.66 | categoryOfSmallCraftFacility | rule | CATSCF |
| 27.67 | categoryOfSpecialPurposeMark | rule | CATSPM |
| 27.68 | categoryOfStructure | rule | INFORM text for some values |
| 27.69 | categoryOfTidalStream | rule | CAT_TS |
| 27.70 | categoryOfVegetation | rule | CATVEG |
| 27.71 | categoryOfWaterTurbulence | rule | CATWAT |
| 27.72 | categoryOfWeedKelp | rule | CATWED |
| 27.73 | categoryOfWreck | rule | CATWRK |
| 27.74 | categoryOfZoneOfConfidenceInData | rule | CATZOC |
| 27.75 | colour | rule | COLOUR |
| 27.76 | colourPattern | rule | COLPAT |
| 27.77 | communicationChannel | rule | COMCHA |
| 27.78 | condition | rule | CONDTN |
| 27.79 | contactInstructions | rule | INFORM text |
| 27.80 | dateDisused | dropped | S-101 enhancement (§27.80) |
| 27.81 | dateEnd | assembled | DATEND / PEREND / SUREND |
| 27.82 | dateFixed | dropped | S-101 enhancement (§27.82) |
| 27.83 | dateStart | assembled | DATSTA / PERSTA / SURSTA |
| 27.84 | dateVariable | dropped | S-101 enhancement (§27.84) |
| 27.85 | dayOfWeek | dropped | S-101 enhancement (§27.85) |
| 27.86 | dayOfWeekIsRange | dropped | S-101 enhancement (§27.86) |
| 27.87 | depthRangeMaximumValue | rule | DRVAL2 |
| 27.88 | depthRangeMinimumValue | rule | DRVAL1 |
| 27.89 | destination | dropped | S-101 enhancement (§27.89) |
| 27.90 | distanceMarkVisible | rule | CATDIS |
| 27.91 | distanceUnitOfMeasurement | assembled | INFORM (measuredDistanceValue) |
| 27.92 | dredgedDate | rule | SORDAT |
| 27.93 | elevation | rule | ELEVAT |
| 27.94 | estimatedRangeOfTransmission | rule | ESTRNG |
| 27.95 | exhibitionConditionOfLight | rule | EXCLIT |
| 27.96 | expositionOfSounding | rule | EXPSOU |
| 27.97 | fileLocator | dropped | S-101 enhancement (§27.97) |
| 27.98 | fileReference | assembled | TXTDSC / NTXTDS (information) |
| 27.99 | flareBearing | dropped | S-101 enhancement (§27.99) |
| 27.100 | flareStack | assembled | a LNDMRK CATLMK 6 |
| 27.101 | frequencyShoreStationReceives | dropped | S-101 enhancement (§27.101) |
| 27.102 | frequencyShoreStationTransmits | rule | SIGFRQ |
| 27.103 | function | rule | FUNCTN |
| 27.104 | headline | dropped | S-101 enhancement (§27.104) |
| 27.105 | height | rule | HEIGHT |
| 27.106 | horizontalClearanceLength | dropped | S-101 enhancement (§27.106) |
| 27.107 | horizontalClearanceValue | assembled | HORCLR |
| 27.108 | horizontalClearanceWidth | dropped | S-101 enhancement (§27.108) |
| 27.109 | horizontalLength | rule | HORLEN |
| 27.110 | horizontalWidth | rule | HORWID |
| 27.111 | iceFactor | rule | ICEFAC |
| 27.112 | iMOAdopted | rule | CATTSS |
| 27.113 | inDispute | assembled | a CTNARE "In dispute" |
| 27.114 | interoperabilityIdentifier | dropped | S-101 enhancement (§27.114) |
| 27.115 | isMRCC | rule | INFORM text |
| 27.116 | jurisdiction | rule | JRSDTN |
| 27.117 | language | dropped | S-101 enhancement (§27.117) |
| 27.118 | liftingCapacity | rule | LIFCAP |
| 27.119 | lightCharacteristic | assembled | LITCHR (rhythmOfLight, sectorCharacteristics) |
| 27.120 | lightVisibility | rule | LITVIS |
| 27.121 | linkage | dropped | S-101 enhancement (§27.121) |
| 27.122 | magneticAnomalyValue | assembled | VALLMA |
| 27.123 | majorLight | dropped | S-101 enhancement (§27.123) |
| 27.124 | marksNavigationalSystemOf | rule | MARSYS |
| 27.125 | maximumPermittedDraught | rule | INFORM text |
| 27.126 | maximumPermittedVesselLength | rule | INFORM text |
| 27.127 | measuredDistance | rule | INFORM text |
| 27.128 | minimumBerthDepth | rule | DRVAL1 |
| 27.129 | mMSICode | assembled | OBJNAM "name; MMSI n" |
| 27.130 | moireEffect | assembled | CATLIT 16 |
| 27.131 | multiplicityKnown | assembled | INFORM (multiplicityOfFeatures) |
| 27.132 | name | assembled | OBJNAM / NOBJNM (featureName) |
| 27.133 | nameOfResource | dropped | S-101 enhancement (§27.133) |
| 27.134 | nameUsage | dropped | S-101 enhancement (§27.134) |
| 27.135 | nationality | rule | NATION |
| 27.136 | natureOfConstruction | rule | NATCON |
| 27.137 | natureOfSurface | rule | NATSUR |
| 27.138 | natureOfSurfaceQualifyingTerms | assembled | NATQUA (surfaceCharacteristics) |
| 27.139 | numberOfFeatures | assembled | INFORM (multiplicityOfFeatures) |
| 27.140 | openingBridge | rule | CATBRG |
| 27.141 | orientationValue | rule | ORIENT |
| 27.142 | pictorialRepresentation | rule | PICREP |
| 27.143 | pilotMovement | dropped | S-101 enhancement (§27.143) |
| 27.144 | product | rule | PRODCT |
| 27.145 | radarBand | assembled | RADWAL |
| 27.146 | radarConspicuous | rule | CONRAD |
| 27.147 | radius | rule | RADIUS |
| 27.148 | referenceDirection | dropped | S-101 enhancement (§27.148) |
| 27.149 | referenceLocation | rule | INFORM text |
| 27.150 | referenceTide | assembled | TS_TSP HW / LW |
| 27.151 | referenceTideType | dropped | S-101 enhancement (§27.151) |
| 27.152 | referenceYearForMagneticVariation | rule | RYRMGV |
| 27.153 | regulationCitation | dropped | S-101 enhancement (§27.153) |
| 27.154 | reportedDate | rule | SORDAT |
| 27.155 | restriction | rule | RESTRN |
| 27.156 | scaleMinimum | rule | SCAMIN |
| 27.157 | sectorBearing | rule | SECTR1 |
| 27.158 | sectorLineLength | dropped | S-101 enhancement (§27.158) |
| 27.159 | signalDuration | assembled | SIGSEQ (signalSequence) |
| 27.160 | signalFrequency | rule | SIGFRQ |
| 27.161 | signalGeneration | rule | SIGGEN |
| 27.162 | signalGroup | rule | SIGGRP |
| 27.163 | signalPeriod | rule | SIGPER |
| 27.164 | signalStatus | assembled | SIGSEQ brackets (signalSequence) |
| 27.165 | speedLimit | assembled | INFORM (vesselSpeedLimit) |
| 27.166 | speedMaximum | assembled | CURVEL (speed) |
| 27.167 | speedMinimum | dropped | S-101 enhancement (§27.167) |
| 27.168 | speedUnits | assembled | INFORM (vesselSpeedLimit) |
| 27.169 | stationName | assembled | TS_TSP |
| 27.170 | stationNumber | assembled | TS_TSP |
| 27.171 | status | rule | STATUS |
| 27.172 | streamDepth | dropped | S-101 enhancement (§27.172) |
| 27.173 | sweptDate | rule | SORDAT |
| 27.174 | techniqueOfVerticalMeasurement | rule | TECSOU |
| 27.175 | telecommunicationIdentifier | dropped | S-101 enhancement (§27.175) |
| 27.176 | telecommunicationService | dropped | S-101 enhancement (§27.176) |
| 27.177 | text | assembled | INFORM / NINFOM (information) |
| 27.178 | textOffsetBearing | dropped | S-101 enhancement (§27.178) |
| 27.179 | textOffsetDistance | dropped | S-101 enhancement (§27.179) |
| 27.180 | textRotation | dropped | S-101 enhancement (§27.180) |
| 27.181 | textType | dropped | S-101 enhancement (§27.181) |
| 27.182 | timeOfDayEnd | dropped | S-101 enhancement (§27.182) |
| 27.183 | timeOfDayStart | dropped | S-101 enhancement (§27.183) |
| 27.184 | timeRelativeToTide | assembled | TS_TSP hour |
| 27.185 | topmarkDaymarkShape | rule | TOPSHP |
| 27.186 | trafficFlow | rule | TRAFIC |
| 27.187 | underlyingLayer | assembled | the / separator in NATSUR / NATQUA |
| 27.188 | valueOfAnnualChangeInMagneticVariation | rule | VALACM |
| 27.189 | valueOfDepthContour | rule | VALDCO |
| 27.190 | valueOfMagneticVariation | rule | VALMAG |
| 27.191 | valueOfMaximumRange | rule | VALMXR |
| 27.192 | valueOfNominalRange | rule | VALNMR |
| 27.193 | valueOfSounding | rule | VALSOU |
| 27.194 | verticalClearanceUnlimited | dropped | S-101 enhancement (§27.194) |
| 27.195 | verticalClearanceValue | assembled | VERCLR / VERCCL / VERCOP / VERCSA |
| 27.196 | verticalDatum | rule | VERDAT |
| 27.197 | verticalLength | rule | VERLEN |
| 27.198 | vesselClass | dropped | S-101 enhancement (§27.198) |
| 27.199 | virtualAISAidToNavigationType | assembled | NEWOBJ CLSDEF, CLSNAM, INFORM, SYMINS |
| 27.200 | visitorsMooring | assembled | SMCFAC CATSCF 29 |
| 27.201 | visualProminence | rule | CONVIS |
| 27.202 | waterLevelEffect | rule | WATLEV |
| 27.203 | waterwayDistance | assembled | INFORM (measuredDistanceValue) |
| 27.204 | waveLengthValue | assembled | RADWAL |
| 28.1 | categoryOfTemporalVariation | dropped | S-101 enhancement (§28.1) |
| 28.2 | dataAssessment | dropped | S-101 enhancement (§28.2) |
| 28.3 | drawingIndex | dropped | S-101 enhancement (§28.3) |
| 28.4 | fullSeafloorCoverageAchieved | dropped | S-101 enhancement (§28.4) |
| 28.5 | horizontalDistanceUncertainty | assembled | HORACC |
| 28.6 | leastDepthOfDetectedFeaturesMeasured | dropped | S-101 enhancement (§28.6) |
| 28.7 | lineSpacingMaximum | dropped | S-101 enhancement (§28.7) |
| 28.8 | lineSpacingMinimum | dropped | S-101 enhancement (§28.8) |
| 28.9 | maximumDisplayScale | dropped | S-101 enhancement (§28.9) |
| 28.10 | measurementDistanceMaximum | rule | SDISMX |
| 28.11 | measurementDistanceMinimum | rule | SDISMN |
| 28.12 | minimumDisplayScale | dropped | S-101 enhancement (§28.12) |
| 28.13 | optimumDisplayScale | assembled | DSPM CSCL and M_CSCL CSCALE (§3.5) |
| 28.14 | orientationUncertainty | dropped | S-101 enhancement (§28.14) |
| 28.15 | qualityOfHorizontalMeasurement | rule | QUAPOS |
| 28.16 | qualityOfVerticalMeasurement | rule | QUASOU |
| 28.17 | scaleValueMaximum | rule | SCVAL1 |
| 28.18 | scaleValueMinimum | rule | SCVAL2 |
| 28.19 | significantFeaturesDetected | dropped | S-101 enhancement (§28.19) |
| 28.20 | sizeOfFeaturesDetected | dropped | S-101 enhancement (§28.20) |
| 28.21 | source | assembled | SORIND |
| 28.22 | surveyAuthority | rule | SURATH |
| 28.23 | surveyType | rule | SURTYP |
| 28.24 | updateNumber | dropped | S-101 enhancement (§28.24) |
| 28.25 | updateType | dropped | S-101 enhancement (§28.25) |
| 28.26 | uncertaintyFixed | assembled | POSACC / SOUACC / VERACC |
| 28.27 | uncertaintyVariableFactor | dropped | no depth or length to scale it by on the feature (§28.27) |
| 30.1 | defaultClearanceDepth | dropped | portrayal only |
| 30.2 | inTheWater | structural | a PILPNT where a structure stands in the water |
| 30.3 | sectorArcExtension | dropped | portrayal only |
| 30.4 | surroundingDepth | dropped | portrayal only |

</details>

<details>
<summary>Complex attributes (§29): 42 clauses</summary>

| Clause | S-101 | Treatment | S-57 |
|---|---|---|---|
| 29.1 | directionalCharacter | assembled | CATLIT 1 (and 16 for a moiré effect), ORIENT |
| 29.2 | featureName | assembled | OBJNAM / NOBJNM by name usage and language |
| 29.3 | featuresDetected | dropped | S-101 enhancement |
| 29.4 | fixedDateRange | assembled | DATSTA / DATEND |
| 29.5 | frequencyPair | assembled | SIGFRQ |
| 29.6 | horizontalClearanceFixed | assembled | HORCLR, HORACC |
| 29.7 | horizontalClearanceOpen | assembled | HORCLR, HORACC |
| 29.8 | horizontalPositionUncertainty | assembled | POSACC |
| 29.9 | information | assembled | INFORM / NINFOM, TXTDSC / NTXTDS by language |
| 29.10 | lightSector | assembled | LIGHTS, one per light sector |
| 29.11 | measuredDistanceValue | assembled | INFORM "n units" |
| 29.12 | multiplicityOfFeatures | assembled | INFORM "n features" or "Multiple features" |
| 29.13 | onlineResource | dropped | S-101 enhancement |
| 29.14 | orientation | assembled | ORIENT |
| 29.15 | periodicDateRange | assembled | PERSTA / PEREND |
| 29.16 | radarWaveLength | assembled | RADWAL "wavelength-band" pairs |
| 29.17 | rhythmOfLight | assembled | LITCHR, SIGGRP, SIGPER, SIGSEQ |
| 29.18 | scheduleByDayOfWeek | dropped | S-101 enhancement |
| 29.19 | sectorCharacteristics | assembled | LIGHTS, one per light sector |
| 29.20 | sectorInformation | assembled | INFORM / NINFOM on the sector's LIGHTS |
| 29.21 | sectorLimit | assembled | SECTR1 / SECTR2 |
| 29.22 | sectorLimitOne | assembled | SECTR1 |
| 29.23 | sectorLimitTwo | assembled | SECTR2 |
| 29.24 | shapeInformation | assembled | INFORM / NINFOM on the TOPMAR |
| 29.25 | signalSequence | assembled | SIGSEQ, phases joined by +, eclipses in brackets |
| 29.26 | spatialAccuracy | dropped | on spatial records, which the S-101 reader doesn't associate with Spatial Quality (§24.5) |
| 29.27 | speed | assembled | CURVEL |
| 29.28 | surfaceCharacteristics | assembled | positional NATSUR / NATQUA, / before an underlying layer |
| 29.29 | surveyDateRange | assembled | SURSTA / SUREND |
| 29.30 | telecommunications | dropped | S-101 enhancement |
| 29.31 | tidalStreamPanelValues | assembled | TS_TSP |
| 29.32 | tidalStreamValue | assembled | TS_TSP direction and rate per hour |
| 29.33 | timeIntervalsByDayOfWeek | dropped | S-101 enhancement |
| 29.34 | topmark | assembled | TOPMAR, slave of the structure |
| 29.35 | valueOfLocalMagneticAnomaly | assembled | VALLMA, degrees to minutes |
| 29.36 | verticalClearanceClosed | assembled | VERCCL, VERACC |
| 29.37 | verticalClearanceFixed | assembled | VERCLR, VERACC |
| 29.38 | verticalClearanceOpen | assembled | VERCOP, VERACC |
| 29.39 | verticalClearanceSafe | assembled | VERCSA, VERACC |
| 29.40 | verticalUncertainty | assembled | SOUACC, or VERACC on a clearance |
| 29.41 | vesselSpeedLimit | assembled | INFORM "Speed limit is n units", first instance |
| 29.42 | zoneOfConfidence | assembled | CATZOC, POSACC, SOUACC |

</details>

<!-- annex-c-coverage:end -->

## See also

- [Bringing S-57 into the pipeline](../../docs/s57-to-s101.md): convert, view
  and validate S-57 cells with `s100` and SoundCharts.
- [Converting S-101 to S-57](../../docs/s101-to-s57.md): convert S-101 datasets
  to S-57 cells with `s100 s101 convert`.
- [S-401 bundled catalogues](../EncDotNet.S100.Specifications/content/S401/README.md):
  the catalogues inland cells are translated for.
