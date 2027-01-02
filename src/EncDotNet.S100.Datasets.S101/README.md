# EncDotNet.S100.Datasets.S101

This package reads and writes S-101 Electronic Navigational Chart (ENC)
datasets, which are ISO 8211 files (S-100 Part 10a), and runs the S-100
Part 9A Lua portrayal rules that turn their features into drawing
instructions. It also applies sequential update files and validates a cell
against the S-101 Edition 2.0.0 checklist. Reference it when you need the
cell's records, features, updates or validation directly. To open and render a
dataset without wiring catalogues yourself, use the
[`EncDotNet.S100`](../EncDotNet.S100/README.md) package instead.

The same package also reads and portrays S-401 inland ENC datasets, which
share the Part 10a encoding and the Part 9A portrayal model. See
[S-401 inland ENCs](#s-401-inland-encs).

## Install

```bash
dotnet add package EncDotNet.S100.Datasets.S101
```

## Read a dataset

```csharp
using EncDotNet.S100.Datasets.S101;

S101Dataset cell = S101Dataset.Open("path/to/dataset.000");
Console.WriteLine($"{cell.DatasetName}: {cell.FeatureCount} features");

foreach (var feature in new S101VectorSource(cell).GetFeatures().Take(5))
    Console.WriteLine($"{feature.Id} {feature.FeatureType} ({feature.GeometryType})");
```

`S101Dataset` holds the ISO 8211 records as they're encoded. `S101VectorSource`
resolves them into features with WGS 84 geometry and named attributes.
[Reading product data](../../docs/reading-product-data.md) covers this in more
detail.

## Main types

- **`S101Dataset`**: a parsed cell. `Open` reads a file or stream,
  `OpenWithUpdates` applies update files (see
  [Apply sequential updates](#apply-sequential-updates)), and `FromDocument`
  wraps an `S101Document` you already have.
- **`S101Dataset.ReadMetadata`**: reads a cell's `DatasetMetadata` without
  running the portrayal. It's available as a static method for a path or a
  stream, and as an instance method. The metadata holds the declared product
  specification, the geographic extent from a scan of the geometry (`null`
  when the cell has no coordinates), and the `DisplayScale` window from the
  `DataCoverage` `minimumDisplayScale` and `maximumDisplayScale` attributes.
- **`S101Document`** and **`S101DocumentReader`**: the ISO 8211 records. See
  [Record types](#record-types).
- **`S101DocumentWriter`**: encodes an `S101Document` back to ISO 8211. See
  [Write a dataset](#write-a-dataset).
- **`S101VectorSource`**: the `IVectorSource` for the vector pipeline. Surfaces
  resolve both the exterior ring (`Feature.Coordinates`) and any interior rings
  (`Feature.InteriorRings`) from the `RIAS` field (`USAG` = 2). A depth area
  encoded around islands (S-100 Part 10a surface topology) renders with the
  land cut out.
- The portrayal catalogue is the product-neutral `VectorPortrayalCatalogue`
  (`EncDotNet.S100.Portrayals`). It loads the rules, symbols, line styles, area
  fills and colour palettes. `S101DatasetProcessor` runs the Lua rules through
  `S101LuaPortrayal.CreateRuleExecutor` when the catalogue is Lua (S-100
  Part 9a), and the XSLT engine when it is XSLT (Part 9); alerts need a Lua
  catalogue.
- **`S101LuaPortrayal`**: builds the S-101 Lua pass from Core's
  product-neutral parts. `CreateRuleExecutor` returns a `LuaRuleExecutor`
  whose host is Core's `PortrayalLuaDataProvider` over the dataset's data view,
  with the S-101 parts added: the bindings from mariner settings to context
  parameters, a feature-anchor provider for augmented line geometry, a
  spatial-reference resolver that honours curve masks, and the `SAFCON`
  contour label transform. `CreateDataView` and `CreateDataProvider` expose
  the pieces for hosts that build their own. Both `CreateRuleExecutor` and
  `CreateDataView` take an optional `PortrayalWorkaroundSet`; without one they
  match `S101PortrayalWorkarounds` for the feature catalogue's product.
- **`S101PortrayalWorkarounds`**: the portrayal workarounds registered on the
  S-101, S-401 and S-57 profiles. See
  [Workarounds for the bundled Lua rules](#workarounds-for-the-bundled-lua-rules).
- **`S101SoundingSampler`**: returns the charted sounding nearest to a WGS 84
  position. S-101 stores soundings as multipoint records (`RCNM` = 115) with
  many depths per feature, so the search compares individual depth points, not
  whole features. The viewer's depth pick report uses it.
- **`S101VerticalClearances`**: reads a feature's `verticalClearanceFixed`,
  `verticalClearanceClosed`, `verticalClearanceOpen` and
  `verticalClearanceSafe` complexes as `S101VerticalClearance` records: the
  value, `verticalClearanceUnlimited`, `verticalUncertainty.uncertaintyFixed`
  and, from S-101 FC 2.1.0, the `datumDifferenceInformation` datum,
  separation and station. It follows the record's `PAIX` structure, which
  `S101VectorSource`'s flat attribute dictionary loses. `FeatureVerticalDatum`
  reads the FC 2.0.0 `verticalDatum` that structures carried before 2.1.0.
  The route check and the water level adjustment of clearances use it.
- **`S101VerticalShift`**: the water level shifts a re-portrayal applies, per
  feature and per sounding for depths and per feature and clearance complex
  for vertical clearances. The data view `S101LuaPortrayal.CreateDataView`
  builds applies it to simple attributes and to soundings, so the rules read
  adjusted depths and `verticalClearanceValue`s and stay byte-identical
  (S-100 Part 9a).
- **`S101UpdateApplicator`** and **`S101Document.ApplyChanges`**: sequential
  update support.
- **`S101LegacyFeatureNames`**: maps feature class names from earlier editions
  to those of the feature catalogue in use. See [Feature names from earlier editions](#feature-names-from-earlier-editions).

The `S101DatasetProcessor` that renders, picks and validates an S-101 cell is
in [`EncDotNet.S100.Datasets.Pipelines`](../EncDotNet.S100.Datasets.Pipelines/README.md).

`DrawingInstructionParser`, in `EncDotNet.S100.Core`, parses the
`key:value;…` strings the Lua rules emit into `DrawingInstruction` objects. It
handles text alignment (`TextAlignHorizontal`, `TextAlignVertical`), offsets in
millimetres (`LocalOffset`), foreground and background colour with optional
transparency, line placement, and the `AugmentedPoint:GeographicCRS,…` anchor
that the sounding and `DepthNoBottomFound` rules use. Augmented line geometry
(`AugmentedRay`, `ArcByRadius`, `AugmentedPath`) is tessellated into polylines
and passed to the renderer through `LineInstruction.CoordinatesOverride`. That
covers sector light limits and arcs, directional light rays, and all-round
light circles.

## Apply sequential updates

An S-101 cell is issued as a base dataset (`….000`, application profile `1`)
and ordered update files (`….001`, `….002`, …, application profile `2`).
Updates carry insert, delete and modify instructions at record and element
level (S-100 Part 10a). You apply them in order to get the up-to-date cell.

- **`S101Dataset.OpenWithUpdates(basePath, updatePaths)`** opens a base cell,
  applies its update files, and reports the outcome in
  `S101Dataset.UpdateReport`. Its `Updates` list has one `S101UpdateResult`
  per path, in the order given: the `Path`, `UpdateNumber`, `Edition`,
  `S101UpdateOutcome` (such as `Applied`, `Unreadable`, `OtherEdition`, `Gap`
  or `NotReached`) and `Reason`, in English. A message's `Text` is a
  `LocalizableText`, which a host can show in another language.
- **`S101UpdateApplicator.Apply(baseDocument, orderedUpdates, out report)`**
  applies an ordered list of update documents to a base document and returns
  an `S101UpdateReport`, with one result per update in `Updates`.
- **`S101Document.ApplyChanges(update)`** applies one update and returns a new
  document. It mirrors `EncDotNet.S57.S57Document.ApplyChanges`. An update
  names an attribute by its path from the feature (S-100 Part 10a
  §10a-5.1.2): deleting a complex attribute deletes its sub-attributes, and
  the attributes that remain are renumbered.

Application is best-effort. An unreadable file, or an invalid or
non-contiguous update, is recorded in the report, and you can still use the
partly updated cell. An update for another edition of the cell is rejected,
and application stops there. The edition comes from each file's DSID
edition (DSED: `4` for a base cell, `4.1` for its first update); when either
file leaves it empty, the check is skipped.

In an exchange set, `ExchangeSetLoader` groups each base cell with the update
files for it in the same set (`S101ExchangeSetUpdatePlan`) and returns one
up-to-date processor per cell. An update whose base cell isn't in the set is
reported as a warning. Updates aren't applied across exchange sets. See
[Loading datasets](../../docs/loading-datasets.md).

## Write a dataset

`S101DocumentWriter` is the inverse of `S101DocumentReader`. It encodes an
`S101Document` as an ISO 8211 S-101 dataset:

```csharp
using EncDotNet.S100.Datasets.S101;

byte[] bytes = S101DocumentWriter.Write(document);
S101DocumentWriter.WriteToFile("path/to/output.000", document);
await S101DocumentWriter.WriteToFileAsync("path/to/output.000", document);
```

The writer emits a Data Descriptive Record (DDR) covering every field it writes,
with field tags, subfield names and binary formats that match the S-101
encoding. Then it writes:

1. A `DSID` record: identification, structure information, and the feature,
   attribute, information and association code catalogues.
2. The spatial records: `PRID`, `MRID`, `CRID`, `CCID` and `SRID`.
3. The feature records: `FRID`, `FOID`, `ATTR`, `SPAS`, `FACS`, `INAS` and
   `MASK`.
4. The information records: `IRID` and `ATTR`.

A document read from a `.000` file and written back reads as the same document.
The DDR defines `MASK` only when a feature has masks, so a cell without masks
is written exactly as it was before the writer supported them.
Feature-to-feature associations (`FACS`) are written too. The S-57 translator
produces them for bridge and range-system aggregations.

`s100 s57 convert` uses this writer: it translates an S-57 base cell to an
`S101Document` and writes it as a base S-101 cell (application profile `1`).
See [Bringing S-57 into the pipeline](../../docs/s57-to-s101.md).

## Portrayal

The portrayal catalogues for S-101 Editions 2.0.0 and 2.1.0 are bundled, and
2.1.0 is used unless a caller asks for another version (see
[`content/S101`](../EncDotNet.S100.Specifications/content/S101/README.md)). Their
Lua rules run through the `LuaRuleExecutor` and `PortrayalLuaDataProvider` that
`S101LuaPortrayal.CreateRuleExecutor` puts together; S-401 and S-57 (through
its translation to S-101) use the same pass.

The executor sets the context parameters the catalogue declares from
`MarinerSettings`. `PreferredLanguages`, an ordered list of ISO 639-2/T
codes, is sent as the 2.1.0 parameter `PreferredLanguage`, a comma-separated
list, and its first language as the 2.0.0 parameter `NationalLanguage`. `SafetyHeight` (default 20 m) is
the 2.1.0 parameter at or below which a bridge span's vertical clearance raises
the `NavHazard` alert (S-101 PC 2.1.0 `SpanFixed` and `SpanOpening` rules).

`S101PortrayalDataView` is the dataset's `IPortrayalDataView` (see the
[Core README](../EncDotNet.S100.Core/README.md#portrayal-data-view)). It
reads the `S101Document` records in place: spatial records scale coordinates
by the DSSI factors on access, and attribute paths are resolved over the
record's ATTR fields. Feature external ids are the decimal RCID, as in
drawing-instruction feature references; information types use
`"150:RCID"`.

The rules read the dataset through a decorator over that view, built once per
executor and shared across its renders. It reports a feature's class name
mapped to the catalogue's ([Feature names from earlier
editions](#feature-names-from-earlier-editions)) and, for a water level
adjustment, depths, clearances and soundings with the water level applied
(`S101VerticalShift`). Everything else is the encoded data.

Core's `PortrayalLuaDataProvider` implements the Part 13 host functions over
the view (S-100 Part 13 §13-8.2). Lua names the features `1` to `N` in dataset
order; `HostPortrayalEmit` turns the number back into the record id, so
drawing instructions, pick, the instruction cache and alert and depth
adjustment sessions keep using record ids. The provider runs Core's standard
host shims (`PortrayalLuaShims`: the spatial-association and `HostGetSpatial`
shims, `HostSpatialRelate` and `ContainsGuard`) before the S-101 patches, and
evaluates `HostSpatialRelate` (§13-8.2.3.1) with Core's relate over the view.
An association matches the role a rule names (Part 13 §13-8.2.1), and a
spatial record returns its own information associations, such as
`SpatialQuality`. The S-101 host this replaced (before #2088) ignored the role
and returned no information associations for spatial records, so two kinds of
output changed:

- A curve or point whose `SpatialQuality` (`SpatialAssociation` /
  `theQualityInformation`) has a `qualityOfHorizontalMeasurement` other than
  1, 10 or 11 is now drawn as low accuracy, as S-52 has it: DEPCNT03 dashes
  depth contours, DEPARE03 dashes safety-contour edges, QUALIN02 draws coastline
  and land-area edges with `LOWACC21`, and QUAPNT02 adds `LOWACC01` to
  obstructions and wrecks (2.1.0 catalogue; 2.0.0's WRECKS rule doesn't).
- A rule that asks for one role no longer gets the feature's associations
  under the other roles of the same association. For example, a light that
  stands on a pile (`StructureEquipment` / `theStructure`) and carries a fog
  signal (`theEquipment`) places its description by the fog signal's text
  placement only, not the pile's.

S-57 cells are unaffected by the first change: the translation to S-101 builds
no information associations on spatial records. The synthetic cell
`tests/datasets/S101/Synthetic/101AA00HA0001.000` exercises both changes.

### Masked curves

A curve a feature masks (its `MASK` field, S-101 PS §4.8.3) isn't stroked: S-100
Part 9a §9a-11.2.1 has the host suppress masked spatial elements when it runs a
`LineInstruction` or `LineInstructionUnsuppressed`. Both mask indicators hide
the line: a curve truncated by the dataset limit (`MIND` 1), such as the cut
edge of an area where two cells meet, and a curve whose portrayal the producer
suppressed (`MIND` 2), such as the outline of a SeabedArea inside a larger one.
The bundled Lua rules don't read masks; the host applies them.

- `S101VectorSource` gives a feature with masks `Feature.StrokeCurves`: the
  runs of its unmasked curves, following its surfaces' exterior rings or its
  curves, joined where they meet. `FeatureGeometryProvider` passes them on as
  `FeatureGeometry.StrokeParts`, and the scene strokes them in place of the
  outline. Fills, symbols, text and picking still use the whole geometry.
- A curve named by a `SpatialReference` drawing command (the safety contour,
  depth contours) is left out when the feature that names it masks it. A
  composite curve with one masked component draws the rest.
- A masked composite curve masks each of its curves. A mask with any other
  indicator is ignored.

A feature without masks costs nothing more: `StrokeCurves` stays
`null`, and nothing is built for it. A feature with masks looks each curve up
in its own masks: a short list is scanned, a long one is put in a set once.

### Workarounds for the bundled Lua rules

The files in `content/S101/<version>/pc/` in `EncDotNet.S100.Specifications` are
byte-identical to the IHO S-101 portrayal catalogue. When an upstream rule has
a defect that breaks real cells, a portrayal workaround in
`S101PortrayalWorkarounds` corrects it instead of an edit to the catalogue. Each
is a `PortrayalWorkaround` (from `EncDotNet.S100.Portrayals`) with an id, the
reason, the upstream issue where there is one and the hook it uses. The
engine-prelude (H2) workarounds patch the affected global function after the
rules load, in order. The current workarounds are:

- **`contains`** (Core's `PortrayalLuaShims.ContainsGuard`, run for every Lua
  catalogue): defines a global function that the upstream rules use but don't
  define.
- **`GetFeatureName` and `PortrayFeatureName`** (`s101.feature-name-usage`,
  H2, S-101 and S-401): the upstream rules only pick a
  name when both `name` and `nameUsage` are present, but the S-101 feature
  catalogue declares `nameUsage` as optional (`0..1`). Cells that omit it are
  valid but render without names. The patch treats a missing `nameUsage` as the
  default `1`, so area and point feature names (built-up areas, named sea
  areas, churches, and so on) are drawn. It matches languages in the order of
  `PreferredLanguage` (2.1.0) or, for a 2.0.0 catalogue, `NationalLanguage`.
  A name labelled `und` (undetermined) is national text, so it's used for any
  preferred language other than English that no name is labelled with.
  `GetInformationText` chooses its text the same way.
- **`SpanFixed` and `SpanOpening`** (`s101.span-clearance-guard`, H2,
  2.1.0): the rules read
  `verticalClearanceFixed.verticalClearanceValue` (and the closed and open
  clearances) without checking that the complex is present, so a span without
  a clearance fails and gets the default symbol. The patch passes the rule an
  empty complex in that case, and the span is drawn and raises `NavHazard` as
  the rule intends for an unknown clearance.

- **Legacy feature names** (`s101.legacy-feature-names`, data-view decorator,
  H3): see [Feature names from earlier editions](#feature-names-from-earlier-editions).
- **`SAFCON` contour labels** (`s101.safcon-label-merge`, instruction transform,
  H5): `S101SafconTransform` merges the per-digit `SAFCON` label symbols into
  one text label, setting `TextInstruction.KnockoutLine` on line-placed contour
  labels so the contour stroke breaks cleanly behind the digits without a solid
  halo. This is a presentation choice rather than a catalogue defect.
- **S-401 only** (`s401.waterway-profile-entry-point` and
  `s401.communication-area-viewing-group`, H2): the `S401PortrayalPatches`
  scripts, scoped to the S-401 catalogue.

`PortrayalWorkaroundRegistryTests` in
`EncDotNet.S100.Pipelines.Tests` fails when a bundled catalogue no longer has a
defect, so the workaround can be removed.


### Portrayal trace messages

The Part 9A rules write `Debug.Trace` messages for expected fallbacks that the
specification allows. For example, the `OBSTRN07` rule reports "Neither
valueOfSounding or defaultClearanceDepth have a value" for an `Obstruction`,
`Wreck` or `UnderwaterAwashRock` with no depth value. `main.lua` then uses the
default symbology and the cell still renders. These messages aren't errors.

The host sends all Lua and host trace output to the optional `trace`
parameter of `S101LuaPortrayal.CreateDataProvider`, an `Action<string>`. If you don't pass one,
messages go to `System.Diagnostics.Trace`, which prints nothing unless a
listener is attached. Pass your own action to capture them, for example behind
a debug option or in tests. `s100 render … --debug` writes the `[Lua]` and
`[Host]` messages to standard error and leaves standard output and the PNG
unchanged.

### Feature names from earlier editions

The Lua rules use the feature class names of their edition: for
example, `LateralBuoy.lua` defines `function LateralBuoy`. `main.lua` runs a
feature's rule with `require(feature.Code)` and then `_G[feature.Code](...)`.
Cells made against an earlier S-101 feature catalogue use the older names
(`BuoyLateral`, `BeaconCardinal`, `MooringWarpingFacility`, …). No 2.0.0 rule
matches them, so `require` fails and the feature is drawn with the default
symbol (`QUESMRK1`).

`S101LegacyFeatureNames.Normalize` maps the older class names to their current
equivalents so the right rule runs. It covers:

- Buoy and beacon classes whose words were reordered: `BuoyLateral` →
  `LateralBuoy`, `BeaconCardinal` → `CardinalBeacon`, and so on.
- Classes merged in 2.0.0: `RestrictedAreaNavigational` and
  `RestrictedAreaRegulatory` → `RestrictedArea`; `TrafficSeparationZone` and
  `TrafficSeparationLine` → `SeparationZoneOrLine`; `BuoyEmergencyWreckMarking`
  and `BuoyNewDangerMarking` → `EmergencyWreckMarkingBuoy`.
- Classes S-101 FC 2.1.0 replaced: `SweptArea` → `HighConfidenceDepthArea` and
  `CollisionRegulationsLimit` → `CollisionRegulations`. These map only when the
  feature catalogue in use doesn't define the old name and defines the new
  one, so a cell portrayed with the 2.0.0 catalogue keeps its 2.0.0 names.

Only the feature class name is mapped. FC 2.1.0 also moves some attributes out
of complexes: `orientationValue` on `TidalStreamFloodEbb` and
`CurrentNonGravitational`, and `numberOfFeatures`, which replaces the removed
`multiplicityOfFeatures` complex. Where a rule finds no `orientationValue`, the
decorator reads the one nested in `orientation`, so a 2.0.0 stream still draws
its arrow at the encoded orientation. No rule reads `numberOfFeatures`. Both
apply only to portrayal, through the
`s101.legacy-feature-names` data-view decorator that
`S101LuaPortrayal.CreateDataView` applies. The
reader, vector source, validation and feature info keep the names as encoded.

`MooringWarpingFacility` was removed in 2.0.0, so its mapping depends on
`categoryOfMooringWarpingFacility`: dolphin → `Dolphin`, bollard → `Bollard`,
post or pile → `Pile`, mooring buoy → `MooringBuoy`. Other categories, and a
missing or empty category, map to the `Default` rule, so `require` always
finds a module and the feature gets the default symbology instead of failing
with `module 'MooringWarpingFacility' not found`. These mappings are
approximate. Only the class name changes, not the attributes the 2.0.0 rule
reads, so the symbol may be generic. If the target rule rejects the feature's
geometry type, the error is caught by the `pcall` in `main.lua` and the
feature falls back to the default symbology.

## S-401 inland ENCs

S-401 is the Inland ENC Harmonization Group (IEHG) inland ENC product. It
uses the same encoding and portrayal model as S-101, so this package reads it
and `S101DatasetProcessor` portrays it with the bundled S-401 catalogues. The
processor takes the catalogue's product specification as a parameter.
`S101VectorSource` reports the product that the dataset's `DSID` record
declares. Everything in this package except the validation rule pack applies
to S-401 too. For the bundled S-401 catalogues, see
[S-401 bundled catalogues](../EncDotNet.S100.Specifications/content/S401/README.md).

## Record types

`S101DocumentReader` reads these ISO 8211 record types:

| Tag | Record type | Contents |
|-----|-------------|----------|
| DSID | Dataset identification | Version, edition, product specification |
| DSSI | Dataset structure information | `COMF` and `SOMF` scaling factors |
| CSID | Coordinate reference systems | One `CRSH` per CRS; a vertical CRS adds `CSAX` and its `VDAT` datum (S-101 §5, Annex B-5.1.9 to B-5.1.12) |
| PRID | Point | One 2D coordinate (`C2IT`), or a 3D one (`C3IT`, in `S101PointRecord.Z`) |
| MRID | Multipoint | 3D sounding arrays in the `C3IL` field (`VCID` leader and a repeating `YCOO`/`XCOO`/`ZCOO` group) |
| CRID | Curve | An ordered coordinate sequence, and its interpolation (`SEGH` `INTP`, in `S101CurveSegmentRecord.Interpolation`) |
| CCID | Composite curve | References to curves |
| SRID | Surface | Ring-based polygon geometry |
| FRID | Feature | Feature type, attributes, spatial associations (with any `SMIN`/`SMAX`), masked curves (`MASK`) |
| IRID | Information type | Records that features refer to |

Features and the spatial records (points, multipoints, curves, composite
curves and surfaces) keep their information associations (`INAS`) in
`InformationAssociations`, such as the SpatialQuality of a geometry (S-101
DCEG §24.5). `S101DocumentWriter` writes them back after the record's
identifier field.

`S101Document.CoordinateReferenceSystems` holds the CSID components and
`SoundingVerticalDatum` the datum of the first vertical CRS, which is the
datum of sounding depths (S-101 §5.3). Its `FeatureCatalogueCode` is the
`verticalDatum` code, such as 3 for mean sea level. The writer writes the
CSID record when the document has CRSs, and sets each `C3IL` `VCID` to the
first vertical CRS.

A feature's `MASK` field (S-100 Part 10a; S-101 PS §4.8.3) is kept in
`S101FeatureRecord.Masks`: each `S101MaskedSpatialType` names a curve or
composite curve of the feature's geometry and why it's masked
(`S101MaskIndicator`: truncated by the dataset limit, or portrayal
suppressed). A feature without masks shares one empty list, so the field
costs one reference per feature. Portrayal doesn't stroke masked curves (see
[Masked curves](#masked-curves)).

Every record identifier field also carries `RVER` (record version) and `RUIN`
(record update instruction). The association, attribute and mask fields carry
their per-element update instructions (`SAUI`, `FAUI`, `IUIN`, `ATIN`,
`MUIN`). The reader keeps all of these so updates can be applied: a `MUIN`
insert adds a mask, and a delete removes the one on the same curve record.

## Validation

The bundled rule pack, `EncDotNet.S100.Datasets.S101.Validation.S101DatasetRules.Default`,
checks a cell against the IHO S-158:100 Ed 1.0.0 generic checks and the
S-158:101 Ed 1.1.0 *ENC Validation Checks* for S-101 Ed 2.0.0, and returns a
`ValidationReport`.
`S101DatasetProcessor.Validate()` runs it for you. To run it directly:

```csharp
using EncDotNet.S100.Datasets.S101.Validation;

var view = S101DatasetView.From(document, decoder);
var report = S101DatasetRules.Default.Run(view);
```

`decoder` is a `FeatureCatalogueDecoder` over the S-101 feature catalogue;
the S-158:100 feature catalogue checks are skipped without it. The rules read the cell through the view types
in `Validation/` (`S101DatasetView`, `S101FeatureView`, `S101AttributeView`),
which use the feature catalogue's names instead of the raw
`S101FeatureRecord` shape.

### S-158:101 checks

A rule that implements an S-158:101 check has the id `S158-101-` plus the
check id, for example `S158-101-101_1226`. Its severity is the check's class
(Critical Error is `ValidationSeverity.Critical`, then Error and Warning), and
its `SourceCheck` names the check and the S-101 clause it cites. The class
comes from the catalogue generated by
[`tools/s158-101-checks`](../../tools/s158-101-checks/README.md), so a rule
can't drift from it. The finding messages are written for this library; the
IHO's check text isn't reproduced, so read the check list for it.

Write a message as an interpolated string where a `ValidationMessage` is
expected, and give the finding helpers that value. The compiler keeps the
sentence and its values apart, which lets a host translate it
([Validation messages](../EncDotNet.S100.Datasets.Pipelines/README.md#validation-messages)).
Write whole sentences: a message with two wordings is two strings, and values
are numbers, ids or names from the data.

The pack implements all 71 Critical checks, all 214 Error checks
and all 106 Warning checks (`101_0005`,
[the general encoding rules](#warning-checks-on-the-general-encoding-rules),
[features and ports](#warning-checks-on-features-and-ports),
[depths and the seabed](#warning-checks-on-depths-and-the-seabed),
[hazards, cables and pipelines](#warning-checks-on-hazards-cables-and-pipelines),
[routeing, aids and lights](#warning-checks-on-routeing-aids-and-lights)
and [masked curves](#warning-checks-on-masked-curves)).
For the Error checks, see
[depths and hazards](#error-checks-on-depths-and-hazards),
[tracks and routeing measures](#error-checks-on-tracks-and-routeing-measures),
[areas and lights](#error-checks-on-areas-and-lights),
[attributes](#error-checks-on-attributes),
[natural features](#error-checks-on-natural-features),
[cultural features and landmarks](#error-checks-on-cultural-features-and-landmarks),
[ports](#error-checks-on-ports),
[text placement and information types](#error-checks-on-text-placement-and-information-types),
[general encoding rules](#error-checks-on-the-general-encoding-rules),
[datums and quality of survey](#error-checks-on-datums-and-quality-of-survey),
[buoyage and quality of bathymetric data](#error-checks-on-buoyage-and-quality-of-bathymetric-data)
and [the remaining ones](#the-remaining-error-checks). The spatial
checks build the geometry with NetTopologySuite in the
cell's integer coordinates, with a tolerance of one unit (1/CMF, S-158:101
§8).

| Checks | What they check |
|--------|-----------------|
| `101_0001`–`101_0004` | The skin of the earth (DepthArea, DredgedArea, LandArea, UnsurveyedArea surfaces) covers the data coverage once: no gaps, no overlaps, each inner curve used once in each direction, and no coverage edge used twice. A curve that lies on the coverage boundary counts as an edge even when the DataCoverage has its own curve there. |
| `101_0005` | Feature identifiers (`FOID`) are unique; Warning. Was `S101-R-2.1` (Error). |
| `101_0007`, `101_0014`–`101_0016` | No crossing of the 180° meridian; loxodromic curves only (`SEGH` `INTP` 4); no `SMIN`/`SMAX` on spatial associations; one geometric primitive per feature. |
| `101_1012`–`101_1017` | Equipment dates against its structure's (`StructureEquipment`). |
| `101_1021`–`101_1026`, `101_1050`–`101_1056` | Features lie in the data coverage; DataCoverage display scales come from S-101 Table 3-1 and agree; DataCoverage and NavigationalSystemOfMarks features exist, don't overlap and cover the same area. |
| `101_1040`, `101_1140`, `101_1182`, `101_1183`, `101_1205` | No scale minimum on a LandArea surface; land features in the water carry `inTheWater`; Gate clearances; Dam on land; SweptArea on water. |
| `101_1204`, `101_1209`, `101_1219`, `101_1409` | Depth contours inside depth or dredged areas match their depth range and don't cross; soundings lie in water areas. |
| `101_1229`, `101_1239`, `101_1240`, `101_1251`, `101_1254`, `101_1268` | Sounding, default clearance depth, height and category combinations on hazards; hazards off depth-area edges; no mangrove curves. |
| `101_1279`–`101_1296` | Navigation lines and tracks run along their `orientation` (one-way within 3° or 5°, two-way also against the reciprocal); range-system tracks agree with their navigation line. |
| `101_1317`, `101_1318`, `101_1408` | The parts of a navigational aid share a point; equipment in the water has a structure or support (a DistanceMark that isn't `distanceMarkVisible` is skipped); no Chart1Feature. |
| `101_2006`, `101_2019` | Soundings have 3-D coordinates (`C3IT` or `C3IL`); a cancellation cell (edition 0) holds only its DSID. |
| `101_1376` | A SpatialQuality associated with a QualityOfBathymetricData that has several `spatialAccuracy` instances has one for each `zoneOfConfidence`, with the same fixed date ranges, in any order. The uncertainties may differ, since they degrade over time (DCEG §24.5.1). |

`101_1005` checks the conditional mandatory attributes of DCEG Table 2-3
(§2.4.3, NOTE 1 and NOTE 2). Each row's prose condition becomes a test on
the data:

| Table 2-3 row | Condition as checked | Attributes |
|---------------|----------------------|------------|
| Land Region, Marine Farm/Culture, Obstruction, Sea Area/Named Water Area, Wreck, Spatial Quality | Always | At least one of the row's attributes, encoded (an unknown value counts, since these have no `*`). |
| Chart 1 Feature | Always | `drawingInstruction` or `featureName`, with a value (`*`). |
| Bridge, Cable Overhead, Conveyor, Pipeline Overhead | Over navigable water: the geometry reaches into the interior of the DepthArea, DredgedArea and UnsurveyedArea surfaces (NOTE 1's definition), so a curve along the shore doesn't count | `openingBridge`; `verticalClearanceFixed` or `verticalClearanceSafe`; `verticalClearanceFixed`. |
| Bridge | `openingBridge` true | `categoryOfOpeningBridge`. |
| Gate | "Navigable at the optimum display scale": the same over-navigable-water test, since water navigable at that scale is encoded as DepthArea, DredgedArea or UnsurveyedArea (DCEG §5.8, §8.9) | `horizontalClearanceOpen`. |
| Archipelagic Sea Lane Area and Axis | Not in an `ASLAggregation` | `nationality`, with a value. |
| Radio Calling-In Point | A point feature | `orientationValue`. |
| Seabed Area (NOTE 2) | Each `surfaceCharacteristics` | `natureOfSurface` or `natureOfSurfaceQualifyingTerms`. |

What isn't checked:
- Traffic Separation Scheme Lane Part's `orientationValue`, required "except
  when the lane part is a junction". A junction lane part is marked only by
  leaving `orientationValue` out (DCEG §16), so the data can't show whether
  the condition holds.
- The rows with a `*` and no condition (Caution Area, Information Area,
  Nautical Information, Non-Standard Working Day), which `101_1004` checks.
- NOTE 3 (`colourPattern` with several colours), which `101_1019` checks.
- The `†` conditions on sub-attributes in the feature tables of DCEG §3–§24
  other than NOTE 2's example. Several have their own checks, such as
  `101_1018` for `fixedDateRange`.

`S101DatasetRules.S158Part101Deferred` is now empty.

#### Update, exchange-set and encoding checks

Some checks compare files: an update with its base cell, a cell with its
exchange catalogue entry. Others read the ISO 8211 update fields that the
reader doesn't keep. These rules read an `S101DatasetFiles` from
`ValidationContext.Services`: the base cell and its update files (name and
bytes), the catalogue's bounding box, bounding polygons and `updateNumber` for
each, and the exchange set's support files. `S101DatasetFiles` is its own
`IServiceProvider`:

```csharp
var files = new S101DatasetFiles
{
    Base = new S101DatasetFile("101AA00DS0001.000", File.ReadAllBytes(basePath)),
    Updates = [new S101DatasetFile("101AA00DS0001.001", File.ReadAllBytes(updatePath))],
};
var report = S101DatasetRules.Default.Run(view, new ValidationContext { Services = files });
```

Without it these rules find nothing. `S101DatasetProcessor.Validate(context)`
passes a context through, `s100 validate` builds one for a cell and its
update files, and `S101ExchangeSetValidation` (in `Datasets.Pipelines`) builds
one for each S-101 cell of an S-100 exchange set, with its catalogue metadata
and support files.

| Checks | What they check |
|--------|-----------------|
| `101_0006`, `101_0008` | An update keeps its base cell's catalogue bounding box and DataCoverage extent; a base cell's catalogue bounding box and bounding polygons reach its DataCoverage's furthest coordinates, to 1/CMF or 10⁻⁶°. |
| `101_0009`, `101_0021`, `101_2005` | No file over 10 MB; an update's catalogue `updateNumber` and DSID name match its extension; an update's `DSRD` isn't before its base cell's. |
| `101_0022` | Picture files in the exchange set are TIFFs. |
| `101_2008`, `101_2010`–`101_2016` | Update control fields: no `C2IL` with a coordinate delete (`COCC`); a composite curve's `CUCO` and `CCOC` agree with its `RUIN`; `CCOC` `NCCO` counts the `CUCO` components and `CCIX` (1-based) addresses components the curve has. |
| `101_2017`, `101_2018`, `101_2020` | An inserted feature has a `FOID` and a deleted or modified one doesn't; records come in the Annex B-1 order (DSID, CSID, information types, points, multi points, curves, composite curves, surfaces, features). |

`S101DocumentWriter` writes information type records before the spatial
records, as Annex B-1 asks; it used to write them after the surfaces.

S-158:101 Ed 1.1.0 §6 also has a place for inter-dataset checks between
adjacent or intersecting cells (order 4), but its check list defines none
yet. A host that adds them can hand sibling datasets to the rules the same
way. The dataset-level checks (`101_0002`, `101_1050`,
`101_1054`, `101_1056`) don't run on an update cell, which holds only its
changes.

#### Error checks on depths and hazards

The Error checks come in batches, a DCEG section at a time
([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)). The
first batch is the 34 Error checks on depths (S-101 DCEG §11) and on
obstructions and hazards (DCEG §13), of which the pack implements 31. Their
findings are `ValidationSeverity.Error`, so they don't fail a cell the way a
Critical finding does.

| Checks | What they check |
|--------|-----------------|
| `101_1197`, `101_1198`, `101_1199`, `101_1201` | A sounding inside a DepthArea isn't equal to its `depthRangeMinimumValue` (unless the area is an isolated shallow area: every skin of the earth feature around it is a deeper DepthArea or DredgedArea), and no sounding is shallower than the minimum of its DepthArea or DredgedArea; a Sounding doesn't repeat the `techniqueOfVerticalMeasurement` of the QualityOfSurvey that covers it; no two spot soundings share a position. Depths are the point's Z divided by `CMFZ`. |
| `101_1206`, `101_1207` | A SweptArea with the extent of a QualityOfBathymetricData has a `depthRangeMinimumValue` equal to that feature's `depthRangeMaximumValue`; SweptAreas don't overlap. |
| `101_1210`, `101_1220`, `101_1221` | Depth contours don't cross or lie on land; a surface that covers and uncovers (`waterLevelEffect` 4) isn't in a DepthArea of 0 m or deeper, and an awash one (5) isn't in a DepthArea deeper than 0 m. |
| `101_1228`, `101_1270`, `101_1271` | A submerged Obstruction or Wreck surface and a FoulGround lie in DepthArea, DredgedArea and UnsurveyedArea; a DiscoloredWater lies in DepthArea and UnsurveyedArea. |
| `101_1230`–`101_1235`, `101_1241`–`101_1246`, `101_1255`–`101_1260` | An UnderwaterAwashRock isn't at a sounding's position. The `valueOfSounding` of a rock, Wreck or Obstruction fits its `expositionOfSounding` against the DepthArea or DredgedArea it lies in (a rock) or overlaps (a wreck or obstruction): within the area's range (1, or not given), shoaler than its minimum (2) or deeper than its maximum, or its dredged depth when it has no maximum (3). |
| `101_1273` | A MarineFarmCulture above water at high water (`waterLevelEffect` 1 or 2) has a `height`. |

The other three, `101_1238`, `101_1250` and `101_1265`, are in the
[last batch](#the-remaining-error-checks).

#### Error checks on tracks and routeing measures

The second batch is the 15 Error checks on tracks and routeing measures
(S-101 DCEG §15), all implemented. Two features share geometry when they use
a common curve segment, or when more than 20 units of the line work of one (a
curve, or a surface's boundary) lie within one unit of the other's; two lines
that cross at more than about 6° share less than that.

| Checks | What they check |
|--------|-----------------|
| `101_1280`, `101_1281`, `101_1282` | A NavigationLine that shares geometry with a RecommendedTrack has the track's `orientationValue` or its reciprocal. A leading line bearing a recommended track (`categoryOfNavigationLine` 3) shares geometry with a RecommendedTrack based on fixed marks (`basedOnFixedMarks` true), and the other way round. S-158:101 words the track side with the S-57 `categoryOfRecommendedTrack` 1. |
| `101_1285` | A NavigationLine, and a RecommendedTrack based on fixed marks, is straight: its vertices lie on the line between its ends drawn straight in latitude and longitude, the rhumb line or the geodesic, within two units or a thousandth of the line's length. Producers draw these lines straight in their own projection, which puts a vertex up to a metre off over a few kilometres. |
| `101_1288` | A RecommendedTrack doesn't cross a LandArea, Pontoon, Hulk or FloatingDock curve or surface, or any feature with `waterLevelEffect` 1 or 2. It may end on a surface's edge. |
| `101_1290` | A NavigationLine with a `measuredDistance` is part of a RangeSystem through a RangeSystemAggregation. S-158:101 asks for the whole measured distance, beacons included, to be grouped; the beacons can't be told from other marks without the group, so only the transit lines are checked. |
| `101_1291`, `101_1292` | A Fairway in a FairwaySystem has no `maximumPermittedDraught`; a FairwaySystem aggregates at least two Fairways. |
| `101_1298` | A DeepWaterRoutePart is covered by DepthArea and DredgedArea features. |
| `101_1300` | A SeparationZoneOrLine shares edges with one TrafficSeparationSchemeRoundabout and nothing else, two or more TrafficSeparationSchemeLanePart or DeepWaterRoutePart features, or a lane part and an InshoreTrafficZone, or a roundabout and a DeepWaterRoutePart or InshoreTrafficZone. |
| `101_1301`, `101_1302` | A TrafficSeparationSchemeBoundary lies on the limit of a TrafficSeparationSchemeRoundabout or lane part, and not on the limit between a SeparationZoneOrLine and a roundabout, lane part or InshoreTrafficZone. |
| `101_1303`, `101_1304`, `101_1305` | A TrafficSeparationSchemeCrossing shares edges with four or more lane parts or TwoWayRouteParts; neither a crossing nor a roundabout overlaps, contains or lies in a SeparationZoneOrLine. |

#### Error checks on areas and lights

The third batch is the 18 Error checks on regulated and restricted areas
(S-101 DCEG §16, §17) and on lights (DCEG §19), all implemented. The light
checks read each rhythm of a light: a `rhythmOfLight` of a LightAllAround,
LightFogDetector or LightAirObstruction, or a `sectorCharacteristics` of a
LightSectored.

| Checks | What they check |
|--------|-----------------|
| `101_1307`, `101_1309`, `101_1310` | A TerritorialSeaArea doesn't overlap, contain or lie in an ExclusiveEconomicZone; a reported anchorage (`categoryOfAnchorage` 15) is a point; a DumpingGround lies in DepthArea and UnsurveyedArea. |
| `101_1314`, `101_1316` | A MarinePollutionRegulationsArea has an `information`, or an associated NauticalInformation has one; a RestrictedArea has a known `restriction`. |
| `101_1322`, `101_1323`, `101_1325` | A `signalPeriod` is the sum of its `signalSequence` durations, on a light's rhythm or on the feature itself (a FogSignal); a fixed light (`lightCharacteristic` 1) has no `signalGroup`, `signalPeriod` or `signalSequence`; any other light has a known `signalGroup` and `signalPeriod`. As worded, `101_1325` also asks a continuous quick or very quick light (`lightCharacteristic` 4 or 5) for a period; most of its findings on real cells are those. |
| `101_1326`, `101_1336` | A LightAllAround or LightFogDetector on a buoy (through StructureEquipment) has no `height`; a LightSectored with a `directionalCharacter` isn't on a buoy. |
| `101_1327`, `101_1328`, `101_1330` | Horizontally or vertically disposed lights (`categoryOfLight` 19 or 20) give a `multiplicityOfFeatures.numberOfFeatures` above 1; an emergency light (17) shares its position with another LightAllAround or LightSectored; a major LightAllAround on land is equipment of a structure, or a structure feature lies at its position. |
| `101_1333`, `101_1334`, `101_1335` | A light sector doesn't give both a directional `orientationValue` and a sector limit bearing. A directional LightSectored isn't a component, with a RecommendedTrack or NavigationLine, of an aggregation (any association ending in `Aggregation`; `101_1335` is the RangeSystemAggregation case): the track or line carries the orientation. |
| `101_1338`, `101_1339` | Not every light sector is deliberately restricted (`lightVisibility` 6); a sector line is no longer than the sector's `valueOfNominalRange`. |

#### Error checks on attributes

The fourth batch is the 23 Error checks on attributes and their values
(S-101 DCEG §27–§29), all implemented. The checks on `periodicDateRange` and
`information` read information types as well as features; a finding on an
information type has `RelatedFeatureId` `"info:{RCID}"` and no location.

| Checks | What they check |
|--------|-----------------|
| `101_1381`, `101_1389`, `101_1392` | A `colourPattern` comes with at least two known `colour` values; a known `depthRangeMaximumValue` isn't less than a known `depthRangeMinimumValue`; a permanent feature (`status` 1) has no `periodicDateRange`. |
| `101_1383`, `101_1384`, `101_1386`, `101_1387` | A `fixedDateRange` ends after it starts and a `surveyDateRange` doesn't end before it starts (dates are compared only when they leave out the same parts); a `periodicDateRange` with a known start has a known end, and the other way round. |
| `101_1390`, `101_1399`–`101_1402` | A `horizontalClearanceFixed` with a `horizontalDistanceUncertainty`, and a `verticalClearanceFixed`, `…Closed`, `…Open` or `…Safe` with a `verticalUncertainty.uncertaintyFixed`, has a known clearance value. |
| `101_1393`, `101_1394`, `101_1395` | An always-submerged feature (`waterLevelEffect` 3) doesn't lie in or cross a LandArea surface or an intertidal DepthArea (`depthRangeMaximumValue` 0 m or less), as a curve or surface; as a point, it lies in a DepthArea deeper than 0 m, a DredgedArea or an UnsurveyedArea, and not on a LandArea point or curve. A DepthArea with no maximum counts as deeper than 0 m when its minimum is at least 0 m. |
| `101_1396`, `101_1397`, `101_1398` | A surface, point or curve that covers and uncovers or is awash (`waterLevelEffect` 4 or 5) doesn't lie in a LandArea surface. A point or line on the coastline isn't in it. |
| `101_1403`, `101_1404`, `101_1405` | No two `information` instances repeat a `fileReference`; each has a known `fileReference` or `text`; one with a `fileLocator` has a known `fileReference`. |
| `101_1406`, `101_1407` | A `sectorLimit` with a known bearing on one limit has a different known bearing on the other. |

#### Error checks on natural features

The fifth batch is the 17 Error checks on natural features (S-101 DCEG §5),
all implemented. Features share geometry as they do for the
[tracks and routeing measures](#error-checks-on-tracks-and-routeing-measures).

| Checks | What they check |
|--------|-----------------|
| `101_1108`, `101_1109`, `101_1129` | A Coastline shares geometry with a LandArea; it doesn't lie inside a LandArea surface, or run between two LandArea surfaces along a ShorelineConstruction or DryDock that isn't under construction, under reclamation or planned (`condition` 1, 3, 5); along a lava flow (LandRegion, `categoryOfLandRegion` 14) it has `natureOfSurface` 11. |
| `101_1110` | No curve of a Coastline or ShorelineConstruction lies on a River, Canal, Lake, DockArea, DryDock or LockBasin and on no DepthArea, DredgedArea or UnsurveyedArea. |
| `101_1116` | The boundary of a LandArea surface lies on the features of S-158:101 linked table `101_1116`: coastline and shoreline curves, inland water and other LandArea surfaces, and dry (`waterLevelEffect` 1, 2 or 6) causeways, wrecks, obstructions and the like. The limit of the DataCoverage counts too, since a cell cuts land there; up to 20 units of open boundary are allowed. |
| `101_1117`, `101_1118` | A LandArea point or curve inside a LandArea surface lies in a Canal, Lake or River surface; an IslandGroup isn't named like a LandArea it aggregates. |
| `101_1119`, `101_1120`, `101_1125` | A LandElevation curve and a Waterfall lie on land; a LandElevation point touches a LandArea or a Wreck dry at high water. |
| `101_1121`, `101_1122`, `101_1127` | A River or Lake doesn't have the extent of a SeaAreaNamedWaterArea; a River, Canal or Lake lies in LandArea surfaces. |
| `101_1133`, `101_1134`, `101_1135`, `101_1136` | An IceArea lies in LandArea, UnsurveyedArea and DepthArea surfaces; SlopingGround and a SlopeTopline lie on land; a Tideway lies in intertidal DepthAreas (`depthRangeMaximumValue` 0 m or less). |

#### Error checks on cultural features and landmarks

The sixth batch is the 14 Error checks on cultural features and landmarks
(S-101 DCEG §6–§7), all implemented. A feature is in a BridgeAggregation in
either role. A Bridge with no geometry has the extent of the other members
of its aggregation.

| Checks | What they check |
|--------|-----------------|
| `101_1137`, `101_1167` | A BuiltUpArea, and a WindTurbine with `elevation`, lie in LandArea surfaces or on a LandArea point. |
| `101_1143`, `101_1153` | A PylonBridgeSupport in a BridgeAggregation has a known `categoryOfPylon` of 4 (bridge pylon/tower) or 5 (bridge pier); a SpanFixed or SpanOpening is part of a BridgeAggregation. |
| `101_1146`, `101_1147`, `101_1149` | A Bridge with no geometry is part of a BridgeAggregation and over navigable water (DepthArea, DredgedArea or UnsurveyedArea); a Bridge over navigable water is part of a BridgeAggregation. |
| `101_1156` | A CableOverhead with `verticalDatum` has `verticalClearanceFixed` or `verticalClearanceSafe`. |
| `101_1160` | A PylonBridgeSupport with `waterLevelEffect` 1, 2 or 6 lies in LandArea surfaces. |
| `101_1162` | A Tunnel that covers a Canal has no `horizontalClearanceFixed` or `verticalClearanceFixed`. |
| `101_1163`, `101_1165` | Only a windmill Landmark (`categoryOfLandmark` 18) has `condition` 4 (wingless); a bridge or dam Landmark (26, 27) is a point not inside navigable water; one on its edge, at the shoreline, passes. |
| `101_1169`, `101_1170` | An offshore WindTurbine (`inTheWater` true) has no `height` when it floats (`waterLevelEffect` 7) and no `verticalLength` when it doesn't. |

#### Error checks on ports

The seventh batch is the 14 Error checks on ports (S-101 DCEG §8), all
implemented. Features share geometry as they do for the
[tracks and routeing measures](#error-checks-on-tracks-and-routeing-measures).

| Checks | What they check |
|--------|-----------------|
| `101_1172` | A Coastline doesn't run between two LandArea surfaces of which neither is under construction, under reclamation or planned (`condition` 1, 3, 5). |
| `101_1174`, `101_1175` | A Pile curve has `categoryOfPile` 5 (piling); a Pile surface has 6 (area of piles). |
| `101_1176`, `101_1186` | A Dyke surface and a DryDock lie in LandArea surfaces. |
| `101_1177`, `101_1184` | A curve of a Dyke, or of a Dam, between a LandArea and a DepthArea (for a Dyke also a DredgedArea or UnsurveyedArea) is shared with a ShorelineConstruction curve without `categoryOfShorelineConstruction`. |
| `101_1178`, `101_1179` | A ShorelineConstruction surface lies in LandArea, DepthArea and UnsurveyedArea surfaces; one with `waterLevelEffect` 3, 4 or 5 lies in DepthArea and UnsurveyedArea surfaces. |
| `101_1181` | A Gate with a known `verticalDatum` has `verticalClearanceOpen.verticalClearanceValue`. |
| `101_1187`, `101_1188`, `101_1192` | The boundary of a DryDock, a FloatingDock surface or a DockArea isn't shared with a ShorelineConstruction or Coastline curve. |
| `101_1190` | A Pontoon lies in DepthArea, DredgedArea and UnsurveyedArea surfaces. |

#### Error checks on text placement and information types

The eighth batch is the 9 Error checks on text placement and information
types (S-101 DCEG §23–§24), all implemented. A TextPlacement places text
for the feature it has a TextAssociation with. In a ServiceHours, each
`timeIntervalsByDayOfWeek` pairs the n-th `timeOfDayStart` with the n-th
`timeOfDayEnd`; an interval with no `dayOfWeek` applies to every day, and
one that ends at or before its start (past midnight) isn't compared for
overlaps.

| Checks | What they check |
|--------|-----------------|
| `101_1361`, `101_1362` | A TextPlacement doesn't have a smaller-scale `scaleMinimum` than its feature; the TextPlacements of a feature don't share a `textType`. |
| `101_1364` | The time intervals of a `scheduleByDayOfWeek` don't overlap on any day, with `dayOfWeekIsRange` ranges expanded. |
| `101_1365`, `101_1366` | `timeIntervalsByDayOfWeek` instances are in `dayOfWeek` order; within one, the start times and the end times are each in time order. |
| `101_1367`, `101_1371`, `101_1372` | A day range has two `dayOfWeek` values; there are as many start as end times; each interval has a known day or time. |
| `101_1373` | A NauticalInformation with `pictorialRepresentation` is associated only with features whose type allows `pictorialRepresentation`. Needs the catalogue decoder. |

#### Error checks on the general encoding rules

The ninth batch is 21 of the 23 Error checks on the general encoding rules
(S-101 DCEG §2). The other two, `101_1010` and `101_1011` (SpatialQuality
on curves and surfaces), are in the [last batch](#the-remaining-error-checks). An attribute that is
missing has no value; a complex attribute has a value when one of its
sub-attributes has.

| Checks | What they check |
|--------|-----------------|
| `101_1001`, `101_1002` | A `multiplicityOfFeatures` with a known `numberOfFeatures` has `multiplicityKnown` true, and one with `multiplicityKnown` true has a `numberOfFeatures`. |
| `101_1004` | A feature or information type of S-158:101 linked table `101_1004` has a value for every attribute of one of its row's alternatives. |
| `101_1008` | A feature or information type whose `information` instances all have a known `language` has one in English; an instance without a language is in English. |
| `101_1018`, `101_1019` | A `fixedDateRange` has a known start or end; a feature other than a light with more than one `colour` has a known `colourPattern`. |
| `101_1022` | The updates don't move the DataCoverage boundary of the base cell by more than 0.25 mm at its optimum display scale. Needs `S101DatasetFiles`. |
| `101_1027` | `height` is `elevation` plus `verticalLength` when all three are known. |
| `101_1028`–`101_1031` | No two `featureName` instances repeat a name and language; at most one has `nameUsage` 1; one with `nameUsage` 2 has one with 1; no two displayed names share a language. |
| `101_1033`, `101_1036`–`101_1039` | The components of a range system, deep water route, fairway system, two-way route or traffic separation scheme aggregation have the same known `scaleMinimum`. |
| `101_1042` | A known `scaleMinimum` is a smaller scale than the `optimumDisplayScale` of the DataCoverage that covers the feature. |
| `101_1368`–`101_1370` | A ServiceHours time interval doesn't start when it ends, and has both a known start and a known end. |

#### Error checks on datums and quality of survey

The tenth batch is the 14 Error checks on sounding and vertical datums and
quality of survey (S-101 DCEG §3.9–§3.11, with `101_1043` of §3.0 and
§3.10). A feature that reaches into a datum area without lying within it
spans the boundary; a sounding on a datum boundary that is also the limit of
the data coverage doesn't.

| Checks | What they check |
|--------|-----------------|
| `101_1043` | An intertidal DepthArea doesn't lie in a VerticalDatumOfData and a SoundingDatum with the same `verticalDatum`. |
| `101_1088`, `101_1097` | SoundingDatum areas don't overlap; nor do VerticalDatumOfData areas. |
| `101_1089`, `101_1091`, `101_1094` | A Sounding or DepthNoBottomFound doesn't cross or lie on a SoundingDatum boundary, and a group of soundings lies within one SoundingDatum. |
| `101_1090` | A curve or surface with a known depth value lies within one SoundingDatum. |
| `101_1092` | The covering SoundingDatum's `verticalDatum` is the `VDAT` datum of the vertical CRS. The reader doesn't keep each sounding's `VCID`, so this is checked for a cell with one vertical CRS. |
| `101_1095`, `101_1096`, `101_1098` | A feature with a `verticalDatum` has a known `elevation`, `height` or `verticalClearanceValue`; one with such a value lies within one VerticalDatumOfData; so does a LandElevation curve. |
| `101_1099`, `101_1101`, `101_1105` | A QualityOfSurvey that details detected features says significant features were detected; its minimum measurement distance isn't above the maximum; its minimum scale is a smaller scale than the maximum. |

#### Error checks on buoyage and quality of bathymetric data

The eleventh batch is 20 of the 23 Error checks on local direction of
buoyage and quality of bathymetric data (S-101 DCEG §3.7–§3.8). The other
three, `101_1071`–`101_1073`, compare a feature's uncertainty with a zone
of confidence category and are in the [last batch](#the-remaining-error-checks). A
QualityOfBathymetricData's values may sit on the feature, in its
`zoneOfConfidence`, or on an associated SpatialQuality; the checks read all
three.

| Checks | What they check |
|--------|-----------------|
| `101_1057`–`101_1059` | LocalDirectionOfBuoyage areas don't overlap, lie in NavigationalSystemOfMarks areas and have their `marksNavigationalSystemOf`. |
| `101_1061`, `101_1062` | DepthAreas and DredgedAreas at scales larger than 1:700 000, and UnsurveyedAreas over bathymetric features, are covered by QualityOfBathymetricData. |
| `101_1063` | QualityOfBathymetricData areas overlap only as depth layers 0.1 m apart. |
| `101_1065`–`101_1067`, `101_1084` | The vertical uncertainty of a rock, wreck or obstruction improves on the worst one of its quality data; a DredgedArea's isn't greater. |
| `101_1069`, `101_1076` | Quality data over an UnsurveyedArea with bathymetric features, and unassessed quality data, have their prescribed values. |
| `101_1075`, `101_1083` | The survey dates of quality data are the latest end and oldest start of the QualityOfSurvey features it covers. |
| `101_1077`, `101_1079` | Detected feature details mean significant features were detected; zones of confidence follow each other in time. |
| `101_1085`, `101_1086`, `101_1087A`, `101_1087B` | Quality data of a SweptArea has no horizontal uncertainty other than 0; quality data has both uncertainties, given once, not both in its zone of confidence and on a SpatialQuality. |

#### The remaining Error checks

The last batch is the other 18 Error checks (S-101 DCEG §2.4.7, §3.3,
§3.8.1, §4.8, §10, §13, §20 and §22), so all 214 are implemented. A zone of
confidence gives a vertical accuracy at a depth: A1 0.5 m + 1 %, A2 and B
1 m + 2 %, C 2 m + 5 %; D and U give none. A feature's uncertainty is no
better than its quality data when it is at least that accuracy for every
zone of confidence, at the feature's `valueOfSounding` (0 m when unknown).

| Checks | What they check |
|--------|-----------------|
| `101_0010` | A point feature other than a LandArea, Obstruction or Wreck doesn't lie in a surface of the same type with the same attributes. |
| `101_0018`, `101_0019` | A real value has no zero before its first significant digit or after its last decimal digit; an integer value has no leading zero. Needs the catalogue decoder for the attribute types. |
| `101_1010`, `101_1011` | A SpatialQuality isn't associated with a surface feature or surface record (a QualityOfBathymetricData's QualityOfBathymetricDataComposition aside, DCEG §24.5); one associated with a curve or composite curve record has no `verticalUncertainty.uncertaintyFixed`. |
| `101_1046` | A geographic feature doesn't repeat the value of an attribute of a meta feature that covers it (identifiers, `scaleMinimum`, `featureName` and `information` aside). |
| `101_1047`–`101_1049` | The vertical uncertainty of a rock, wreck or obstruction is better than the zone of confidence of its quality data. |
| `101_1071`–`101_1073` | So is the vertical uncertainty of a SpatialQuality of a rock, wreck or obstruction, against the zone of confidence with the same fixed date range. |
| `101_1196` | A `tidalStreamValue` with a `speedMaximum` of 0 has no `orientation.orientationValue`. |
| `101_1238`, `101_1250`, `101_1265` | A rock, wreck or obstruction without a known `valueOfSounding` has no SpatialQuality, on the feature or its geometry, with a known vertical uncertainty. |
| `101_1358` | A RadarReflector doesn't lie on a point or surface feature whose type allows `radarConspicuous`. Needs the catalogue decoder. |
| `101_1359` | A CoastGuardStation named as an MRCC has `isMRCC` true. |

#### Warning checks on the general encoding rules

The first Warning batch is 21 of the 22 Warning checks on the general
encoding rules (S-101 PS §4.8 and DCEG §2–§4); `101_0017` is with
[the checks on masked curves](#warning-checks-on-masked-curves). Two curve features share line work as
they do for the Error checks: a common curve segment, or more than 20 units
of one within one unit of the other.

| Checks | What they check |
|--------|-----------------|
| `101_0011`, `101_0012` | A curve feature doesn't share line work with another curve feature of its type. Berths, cables, conveyors, route centrelines, ferry routes, marine farms, navigation lines, piles, pipelines on land and recommended tracks may, unless all their attribute values match. |
| `101_0013` | A curve feature doesn't lie along the boundary of a surface feature of its type with the same attribute values (`reportedDate` and `scaleMinimum` aside). |
| `101_1003` | No two consecutive distinct control points of a curve segment are closer than 0.3 mm at the `optimumDisplayScale` of the DataCoverage it lies in (the largest scale where it lies in several). |
| `101_1006` | A feature has no optional attribute encoded as unknown (empty), and no optional complex attribute whose sub-attributes are all unknown. A danger's `valueOfSounding` and a floating Obstruction's `height` are left alone, since `101_1236`–`101_1272` and `101_1264` ask for them unknown. Needs the catalogue decoder for the multiplicities. |
| `101_1007` | No two `information` instances of a feature have the same `text`. |
| `101_1009` | A NauticalInformation used by one feature has an attribute that the feature's type can't carry; otherwise the feature could carry it. Needs the catalogue decoder. |
| `101_1032`, `101_1034`, `101_1035` | Equipment has the `scaleMinimum` of its structure; the components of an AslAggregation or a BridgeAggregation have the same known `scaleMinimum`. |
| `101_1041` | A known `scaleMinimum` is one of the 24 values of DCEG Table 2-6, each one less than a display scale (1:19,999,999 to 1:999). |
| `101_1044` | An intertidal DepthArea doesn't lie in both a SoundingDatum and a VerticalDatumOfData whose datum is a mean sea level (3, 19 or 26). |
| `101_1045` | A feature's SpatialQuality doesn't repeat the horizontal uncertainty of the QualityOfNonBathymetricData that covers it. |
| `101_1053` | Two DataCoverage features with the same attribute values don't share a boundary. |
| `101_1068`, `101_1070` | A LandArea surface doesn't lie in or overlap a QualityOfBathymetricData; an UnsurveyedArea under one has a bathymetric feature in it. |
| `101_1074` | A QualityOfBathymetricData with a `depthRangeMinimumValue` lies in a SweptArea or in or over another QualityOfBathymetricData. |
| `101_1078`, `101_1080` | Quality data likely to change (`categoryOfTemporalVariation` 2 or 3) has a sequence of zones of confidence, and the sequence is open at both ends. |
| `101_1100` | A QualityOfSurvey with a `measurementDistanceMaximum` of 0 has `fullSeafloorCoverageAchieved` true. |
| `101_1107` | A LocalMagneticAnomaly is 3° or more either way. |

#### Warning checks on features and ports

The second Warning batch is the 27 Warning checks on natural features,
cultural features, landmarks and ports (S-101 DCEG §5–§8, with `101_1191`
and `101_1193`, which also cite §9.1.1). Navigable water is a DepthArea,
DredgedArea or UnsurveyedArea surface; a line or surface lies over it when
more than one unit of it does.

| Checks | What they check |
|--------|-----------------|
| `101_1111`, `101_1112` | A Coastline doesn't run along a curve ShorelineConstruction, or along a surface one on land whose `waterLevelEffect` is 1, 2 or unknown. |
| `101_1113`, `101_1115`, `101_1128` | A Coastline along a marsh is a marshy shore (8) with a SpatialQuality of approximate position (4); along a glacier IceArea, a glacier's seaward end (6); along a salt pan, a flat coast (2). |
| `101_1114` | A cliff SlopeTopline doesn't run along a Coastline. |
| `101_1123`, `101_1124`, `101_1126` | Rapids and waterfalls lie on a River or touch navigable water; rapids lie in LandArea or UnsurveyedArea surfaces; a Waterfall lies on a River. |
| `101_1130`, `101_1131` | A LandRegion meets a LandArea, and doesn't repeat the name and language of the LandArea surface it lies in. |
| `101_1138`, `101_1139` | A River, LockBasin, DockArea, Lake or Canal surface doesn't lie in or overlap a BuiltUpArea; two BuiltUpArea surfaces with the same attribute values don't share a boundary. |
| `101_1141` | A Building or Crane stands on land or on a feature that can carry it (Bridge, Coastline, Dam, Dolphin, FloatingDock, HarbourFacility, LandArea, OffshorePlatform, Pile, Pontoon, PylonBridgeSupport, ShorelineConstruction), alone or together. |
| `101_1142A`, `101_1142B` | A Building or Landmark that is the structure of a LightAllAround (not a flood or strip light) or a LightSectored has `function` 33 (light support). |
| `101_1144`, `101_1145` | A Bridge with a SpanOpening in its BridgeAggregation has `openingBridge` true; one with only SpanFixed components has it false. |
| `101_1148`, `101_1154` | A Bridge in a BridgeAggregation (placed by its components when it has no geometry), a SpanFixed and a SpanOpening lie over navigable water. |
| `101_1152` | A `verticalClearanceValue` of 10 m or more has no decimals. |
| `101_1158` | A disused PipelineOverhead (`status` 4) has no `categoryOfPipelinePipe` or `product`. |
| `101_1161` | A surface that is always dry (`waterLevelEffect` 2) lies on LandArea surfaces. |
| `101_1173` | An edge of a Pontoon, Hulk or FloatingDock surface along a Coastline or ShorelineConstruction is also the edge of a LandArea surface. |
| `101_1180`, `101_1191`, `101_1193` | A Canal, DockArea or LockBasin doesn't have the extent of a SeaAreaNamedWaterArea. |

#### Warning checks on depths and the seabed

The third Warning batch is the 17 Warning checks on water turbulence, depths
and the seabed (S-101 DCEG §10–§12). Features that bound one another are
found by the curve segments they share, as S-101 topology encodes them. An
isolated shallow area is a DepthArea whose every neighbour on the skin of
the earth is a deeper DepthArea or DredgedArea; an isolated deep area is
the reverse.

| Checks | What they check |
|--------|-----------------|
| `101_1194` | A WaterTurbulence surface lies in DepthArea, DredgedArea or UnsurveyedArea surfaces. |
| `101_1202`, `101_1215` | A DredgedArea, or a DepthArea that isn't an isolated shallow area, has a depth range rather than one depth. |
| `101_1203` | A DredgedArea curve that a curve feature uses is also used by a Coastline, ShorelineConstruction, Lake, River, Canal, DockArea or LockBasin. |
| `101_1208` | A curve between a drying area and water that never dries (or an UnsurveyedArea), along a SeabedArea that covers and uncovers, has a 0 m DepthContour unless a Dam, Gate, ShorelineConstruction or LandArea uses it. |
| `101_1211`, `101_1214` | A DepthContour lies between two skin of the earth features, by shared curves or, failing that, shared line work (unless it is in an UnsurveyedArea or DredgedArea); a contour curve shared by two DepthAreas has the smaller of their maximum depths. |
| `101_1212` | No curve feature lies along a DepthArea on the limit of the data coverage. |
| `101_1213`, `101_1216` | A DepthArea's minimum depth is a contour value in the cell (or shallower than all), and its maximum is a contour value (or the cell's deepest). Isolated shallow and deep areas are left to `101_1217` and `101_1218`. |
| `101_1217`, `101_1218` | An isolated shallow area's minimum, or an isolated deep area's maximum, is a contour value or its shallowest (deepest) sounding. For a shoal, the `valueOfSounding` of a rock, wreck or obstruction in it counts as a sounding. |
| `101_1222`, `101_1223` | A curve SeabedArea doesn't run along a surface SeabedArea; a SeabedArea doesn't reach into a LandArea. |
| `101_1224`, `101_1226` | Only the deepest `surfaceCharacteristics` layer is rock; each nature of surface and qualifying term pair is one the check's linked table lists. |
| `101_1225` | A SeabedArea in drying DepthAreas has `waterLevelEffect` 4 (covers and uncovers). |

#### Warning checks on hazards, cables and pipelines

The fourth Warning batch is the 17 Warning checks on hazards, cables and
pipelines (S-101 DCEG §13–§14). The attribute combination checks read the
check's linked table (`S158Part101LinkedTables`): a feature passes when its
attributes match one row, and a multi-valued attribute matches when one of
its values does.

| Checks | What they check |
|--------|-----------------|
| `101_1236`, `101_1247`, `101_1261`, `101_1272` | The sounding attributes of an UnderwaterAwashRock, Wreck, Obstruction or MarineFarmCulture (`valueOfSounding`, `waterLevelEffect`, quality and technique of vertical measurement, and for wrecks and obstructions `height` and `categoryOfWreck`) match a row of the linked table. |
| `101_1237` | A rock shoaler than its surroundings (`expositionOfSounding` 2) is no deeper than the minimum depth of the DepthArea or DredgedArea it lies in. |
| `101_1248` | A surface Wreck or Obstruction repeats the exposition, quality of vertical measurement, vertical uncertainty, sounding and water level effect of the shallowest point danger in it. |
| `101_1249`, `101_1263`, `101_1264` | A Wreck with a `height` shows above water (`waterLevelEffect` 1 or 2); an Obstruction that shows above water has a `height`; a floating Obstruction (7) has `height` encoded as unknown (DCEG §13.6.1). |
| `101_1253` | A mangrove Obstruction surface not along a Coastline has a SpatialQuality of approximate position (4). |
| `101_1262` | An Obstruction with a `product` is a wellhead or diffuser (`categoryOfObstruction` 2 or 3). |
| `101_1267` | A curve Obstruction doesn't run along a surface Obstruction. |
| `101_1274`, `101_1276`, `101_1278` | A CableSubmarine, or a PipelineSubmarineOnLand with a `buriedDepth`, doesn't run onto a LandArea surface (touching its edge is allowed); a CableArea doesn't overlap one. |
| `101_1275`, `101_1277` | A disused (`status` 4) CableSubmarine has no `categoryOfCable`; a disused pipeline or pipeline area has no `categoryOfPipelinePipe`. |

#### Warning checks on routeing, aids and lights

The last Warning batch is the 21 Warning checks of S-101 DCEG §15–§27.
Navigational aid equipment is the feature types that bind the
`theStructure` role of StructureEquipment in the feature catalogue, less
Bollard, DistanceMark and Helipad.

| Checks | What they check |
|--------|-----------------|
| `101_1283`, `101_1284` | A NavigationLine, or a RecommendedTrack whose `basedOnFixedMarks` isn't false, is part of a RangeSystemAggregation; a NavigationLine along a RecommendedTrack is in the same one. |
| `101_1297`, `101_1299` | A DeepWaterRoutePart or DeepWaterRouteCentreline in a DeepWaterRouteAggregation has no `featureName`; a PrecautionaryArea in a TrafficSeparationSchemeAggregation has no `iMOAdopted`. |
| `101_1308`, `101_1311`, `101_1315` | An AnchorageArea doesn't overlap an area where anchoring is prohibited (`restriction` 1); a CautionArea's boundary doesn't run along a DepthContour; a speed restriction (`restriction` 27) has a `vesselSpeedLimit`. |
| `101_1319`, `101_1378` | Aid equipment doesn't repeat its structure's name, and takes part in a StructureEquipment association. |
| `101_1410` | A port or starboard lateral mark, its topmark and its lights have the colour of its IALA system (from the mark or the covering NavigationalSystemOfMarks): IALA A port red, starboard green; IALA B the reverse. Preferred channel marks aren't checked. |
| `101_1324` | A light's `lightCharacteristic` and `signalGroup` go together, as the check's linked table lists. |
| `101_1329` | A LightAllAround of 15 NM or more isn't `majorLight` false. |
| `101_1331`, `101_1332`, `101_1337` | Sectors of a LightSectored with the same characteristic, period and group don't overlap (clockwise from `sectorLimitOne` to `sectorLimitTwo`); a directional sector is no wider than 10°; one without limits has a known orientation unless its structure's range system gives it. |
| `101_1343` | A buoy, light vessel or light float isn't on a LandArea, or on an always-dry FloatingDock, Hulk, Pontoon or ShorelineConstruction. |
| `101_1355`, `101_1356` | A Daymark that isn't equipment stands on a supporting feature; a Daymark at another structure's position is its equipment. |
| `101_1360` | A SmallCraftFacility surface lies on LandArea, ShorelineConstruction, Hulk or Pontoon features. |
| `101_1382`, `101_1388` | A feature under construction or planned has a known `reportedDate`; a periodic feature (`status` 5) whose type allows it has a `periodicDateRange` with a known start and end (needs the catalogue decoder). |

#### Warning checks on masked curves

These two read the masked curves of each feature (`S101FeatureRecord.Masks`,
the `MASK` field). The data limit is the boundary of the union of the
DataCoverage surfaces, matched with the 1/CMF tolerance, so a curve on it
counts whether or not the DataCoverage uses the same curve record. A masked
composite curve masks each of its curves. DataCoverage itself is left out of
both: its boundary is the data limit.

| Checks | What they check |
|--------|-----------------|
| `101_0017` | Every curve of a surface feature that lies on the data limit is masked as truncated by it (`MIND` 1, S-101 PS §4.8.3). One finding per feature, listing the curves. |
| `101_2002` | A surface feature that has no curve on the data limit doesn't have every curve of its boundary masked (`MIND` 1 or 2, Annex B §5.1.33). |

The `s100` CLI has no command that lists the checks;
`S101DatasetRules.Default.Rules` does, with each rule's `SourceCheck`.

The checks are written for S-101 Ed 2.0.0. A cell of an earlier edition uses
some names Ed 2.0.0 changed (association roles, for example), so expect
findings on those.

### S-158:100 checks

`S158Part100Rules` holds the generic IHO S-158:100 Ed 1.0.0 checks that
S-158:101 §5 applies to S-101: the data checks of S-100 Parts 5 and 5a
(feature catalogue), Part 7 (spatial schema) and Part 10a (ISO 8211
encoding). They work on any dataset read into `S101Document`, so an S-401
pack can reuse them. Their ids are `S158-100-` plus the check id, they take
the check's class, and `S101DatasetRules.Default` runs them first.

| Checks | What they check |
|--------|-----------------|
| `100_0001`, `0003`–`0006`, `0012` | Feature types, attributes and associations are in the feature catalogue and bound where they're used (with the upper multiplicity); geometric primitives are permitted; values are listed and have their value type's format. These need the `FeatureCatalogueDecoder`. |
| `100_0007`, `0008`, `0010`, `0076`–`0078`, `0151`, `0152` | Associations: not to the feature itself, not repeated, resolving to a record, and with codes and roles the dataset declares. |
| `100_0019`, `0021`, `0024`, `0030`–`0034`, `0036`, `0037`, `0040`, `0042`, `0044`–`0046`, `0058`, `0059`, `0139`, `0140`, `0143`, `0145`–`0148` | Geometry: curves have segments and begin and end points, don't repeat vertices or cross themselves; composite curves are continuous; surfaces have one exterior ring, clockwise, and anticlockwise interior rings inside it that touch at one point at most; every spatial record is used; a feature uses one kind of primitive and each curve once. |
| `100_0055`–`0057`, `0061`, `0066`, `0070`, `0071`, `0073`–`0075`, `0080`, `0117`, `0149`, `0153` | Records: not empty; features sharing a FOID agree; inserted records have `RVER` 1 and insert all their attributes and associations; attribute indices and parent indices are valid; record ids and coordinates are in range; type and attribute codes are declared. |
| `100_0092`–`0109` | The catalogue fields (`ATCS`, `ITCS`, `FTCS`, `IACS`, `FACS`, `ARCS`) declare each name once, and only names the feature catalogue defines. |

`S158Part100Rules.CoveredBy` lists the checks that repeat one of these in
another Part (for example `100_0144` is `100_0024`), and
`S158Part100Rules.NotImplemented` lists the rest of the 127 applicable
Critical checks with the reason for each: most need parts of the ISO 8211
file the reader doesn't keep (the DDR, record order, duplicate codes,
attributes on associations, the CRS records) or update records (#1827).
`100_0041` (one spatial association per surface feature) is left out because
its text is a question and producers encode multi-surface features;
`100_0135` and `100_0136` wait until the writer writes whole curve segments.
Part 17 is checked on the exchange set, whatever its products, by
`S158Part100ExchangeSetRules` in
[`EncDotNet.S100.ExchangeSets`](../EncDotNet.S100.ExchangeSets/README.md#check-an-exchange-set-against-s-158100).

`S158Part100Rules.CheckCoverage` and
`S101DatasetRules.S158Part101CheckCoverage` count each catalogue's
implemented checks by class, and `s100 validate --list-checks` prints them.
The S-158:100 counts take every check S-158:101 §5 applies to S-101 except
those of Part 17, which `S158Part100ExchangeSetRules.CheckCoverage` counts, and
count a check in `CoveredBy` as implemented.

An update instruction of `None` marks a record built in memory, such as the
S-57 translator's output; the checks on update instructions skip it.

### Rule ids before S-158

| Old id | Old severity | New id | Severity |
|--------|--------------|--------|----------|
| `S101-R-1.1` | Error | `S158-100-100_0149` | Critical |
| `S101-R-1.2` | Error | `S158-100-100_0070` (code not in `ATCS`) and `S158-100-100_0004` (not bound where it sits) | Critical |
| `S101-R-2.1` | Error | `S158-101-101_0005` | Warning |
| `S101-R-3.1` | Error | `S158-100-100_0010` | Critical |
| `S101-R-3.2` | Error | `S158-100-100_0024` | Critical |
| `S101-R-3.3` | Error | `S158-100-100_0143` | Critical |
| `S101-R-4.1` | Warning | `S158-100-100_0005` | Critical |
| `S101-R-5.1` | Warning | `S158-100-100_0066` | Critical |
| `S101-R-5.2` | Warning | `S158-100-100_0010` | Critical |
| `S101-PROJ-PARSE` | — | unchanged: reserved for future parser findings | — |

A finding about a feature carries its location: the position of a single-point
feature, or else the WGS 84 envelope of its geometry. Geometry findings also
carry the ring's envelope and the vertex at the gap (`100_0024`), the break
(`100_0143`) or the crossing (`101_1209`), so a map overlay can mark them.

S-57 cells aren't checked with this pack: they get the S-58 checks on the cell
itself. See [`EncDotNet.S100.Datasets.S57`](../EncDotNet.S100.Datasets.S57/README.md#validation).

The pack doesn't run on S-401 datasets: `Validate()` returns `null` for them,
which means no rule pack is available.

For your own rules and the validation API, see
[Custom catalogues and validation](../../docs/catalogues-and-validation.md).

## See also

- [Reading product data](../../docs/reading-product-data.md): S-101 features
  alongside the other products.
- [Loading datasets](../../docs/loading-datasets.md): exchange sets and updates
  through the `EncDotNet.S100` facade.
- [Bringing S-57 into the pipeline](../../docs/s57-to-s101.md): read S-57 cells
  through this package's portrayal.
