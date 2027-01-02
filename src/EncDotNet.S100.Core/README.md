# EncDotNet.S100.Core

`EncDotNet.S100.Core` holds the abstractions and pipeline framework that the
other EncDotNet.S100 packages share: asset sources, HDF5 and Lua interfaces,
the coverage and vector portrayal pipelines, the validation framework, dataset
metadata, spec-version checks and dynamic feature sources. Reference it
directly when you write a product reader, an HDF5 or Lua backend, a validation
rule pack or a rendering host. If you only want to open and render datasets,
use the [`EncDotNet.S100`](../EncDotNet.S100/README.md) facade, which brings
this package in.

## Install

```bash
dotnet add package EncDotNet.S100.Core
```

## Example: read a file from a folder or ZIP

Readers get their files through `IAssetSource`, so the same code reads from a
folder or a ZIP archive:

```csharp
using EncDotNet.S100.Core;

using IAssetSource source = FileSystemAssetSource.Create("path/to/exchange-set");
// or: using IAssetSource source = ZipAssetSource.Create("path/to/exchange-set.zip");

await using Stream catalogue = await source.OpenAsync("CATALOG.XML");
```

## Main entry points

### Asset sources

`IAssetSource` (namespace `EncDotNet.S100.Core`) reads files by relative path.
`FileSystemAssetSource` reads from a folder, `ZipAssetSource` from a ZIP
archive, and `CachingAssetSource` caches reads from another source.
`FindPathIgnoringCase` returns the stored spelling of a path that differs only
in letter case (upstream catalogues often reference files with the wrong
case), or `null`; the three built-in sources implement it. `IsDecrypted` says
whether the source decrypts a file as it reads it, in which case nothing derived
from the file may be written to disk. A source that wraps another must forward
it.

### HDF5

`IHdf5File` and `IHdf5Group` (namespace `EncDotNet.S100.Hdf5`) read HDF5 data
without binding to a specific HDF5 library.
[`EncDotNet.S100.Hdf5.PureHdf`](../EncDotNet.S100.Hdf5.PureHdf/README.md)
implements them.

`IHdf5Group.TryGetDatasetShape` returns a dataset's dimensions without
reading its data, or `null` when there's no such dataset or the backend can't
tell. `Hdf5DataOffset` uses it to recognise a regular grid with its values at
the cell centres: `dataOffsetCode` 5 with a `values` array one row and one
column smaller than the grid points (S-100 Part 10c Table 10c-10; S-104
Ed 2.0.0 §10.2.2.7, Note). The S-104 and S-111 readers read such a grid at
the cell centres.

HDF5 readers throw two exception types:

- `S100DatasetSchemaException`: a required attribute or group is missing or
  malformed.
- `S100DatasetNotSupportedException`: the file uses an optional part of the
  specification that the reader doesn't implement yet.

Both carry the product, file, group path and specification reference, and a
`WithFile(...)` helper that processors use to attach the source file name.
`S100DatasetSchemaException` also carries an optional `AdditionalContext`, set
with `WithAdditionalContext(...)` and kept across `WithFile(...)`. Readers use
it to add an explanation, such as a note that the dataset declares an
unexpected product-specification edition.

`Hdf5RequiredAttributeExtensions` provides `ReadRequiredDoubleAttribute`,
`ReadRequiredInt64Attribute` and `ReadRequiredStringAttribute`. They turn a
backend's "missing attribute" failure into these typed exceptions.

### Lua scripting

`ILuaEngine` and `ILuaContext` (namespace `EncDotNet.S100.Scripting`) run
sandboxed Lua portrayal scripts. `S100LuaHost` is the host API the scripts
call.
[`EncDotNet.S100.Scripting.LuaCSharp`](../EncDotNet.S100.Scripting.LuaCSharp/README.md)
(the default) and
[`EncDotNet.S100.Scripting.MoonSharp`](../EncDotNet.S100.Scripting.MoonSharp/README.md)
implement the engine. `LuaEngineKind` names them, and `LuaEngineKinds` parses
a name such as `luacsharp` and reads the `S100_LUA_ENGINE` override.

### Coverage pipeline

`ICoverageSource`, `ICoverageRenderer<T>` and `CoveragePipeline` (namespace
`EncDotNet.S100.Pipelines.Coverage`) render gridded data, with
`GridGeoreferencer`, `CoverageColorScheme` and `StyledCoverageLayer`.

- `ICoverageStyle.ResolveColorScheme` returns
  `CoverageColorScheme?`. Catalogues that only emit symbols, such as S-111's
  arrow-only portrayal, return `null`. The coverage renderers throw if you pass
  them a layer with a `null` scheme.
- `CoveragePipeline.ProcessAsync` takes an optional `Viewport`. When you pass
  one, it uses `GridRegion.FromViewport` to sample only the cells inside the
  viewport, at the viewport's ground resolution. It clamps the subset to the
  intersection of the viewport and the grid's cells (`GridMetadata.CellExtent`,
  half a spacing past the outer grid points), and picks a stride so the
  ground resolution isn't finer than the cell size. Without a viewport it
  samples the full grid.
- For a grid in a CRS other than EPSG:4326, also pass `wgs84ToNative`, an
  `ICrsTransform` from WGS 84 to the grid's CRS.
- The georeferencer on the resulting `StyledCoverageLayer` is built from the
  sampled subset's `GridMetadata`: its origin is adjusted for the subset and
  its spacing scaled by the stride. A sampled subset is drawn at its true
  location.
- Viewport sampling happens when the pipeline builds the layer.
- `UnsupportedGridException` (a `NotSupportedException`) is what grid readers
  throw for input that isn't a regular latitude/longitude grid: curvilinear,
  projected, unevenly spaced, an unstructured mesh or a regional grid across
  the antimeridian. The NetCDF water level reader throws it, and the weather
  model's `UnsupportedWeatherGridException` derives from it.
- `ICoverageSource` can also serve an overview pyramid (S-100 Part 10c):
  `AvailableOverviewLevels` lists the levels and `SelectOverviewLevel` picks one.
  `CoveragePyramid` and `CoveragePyramidBuilder` (namespace
  `EncDotNet.S100.Pipelines.Coverage.Pyramid`) build one in memory.

### Vector pipeline

`IVectorSource`, `IVectorPortrayalCatalogue` and `VectorPipeline` (namespace
`EncDotNet.S100.Pipelines.Vector`) run vector portrayal. The output is the
`DrawingInstruction` hierarchy (`AreaInstruction`, `LineInstruction`,
`PointInstruction`, `TextInstruction`), modelled on the S-100 Part 9 display
list.

- `PortrayalEngineSelector` chooses a catalogue's engine and its one entry
  rule from its `PortrayalRule` list. Every rule file `lua` selects Lua (S-100
  Part 9a), every rule file `xslt` selects XSLT (Part 9); the `fileFormat`
  (Part 9 §9-13.3.31) is read case-insensitively, and a catalogue mixing the
  two throws `PortrayalCatalogueLoadException` (Part 9a §9a-10, §9a-13). The
  entry rule is the product's default if the catalogue has it, else the
  top-level rule `main` or `mainRule`, else the only top-level rule; anything
  else throws, listing the candidates.
- Rule execution is pluggable behind `IVectorRuleExecutor`. There are two
  implementations:
  - `Pipelines.Vector.Xslt.XsltRuleExecutor` (S-100 Part 9 §9.4) loads the
    FeatureXML from an `IFeatureXmlSource` as an `XPathNavigator`, runs the
    entry rule's XSLT transformation over it and assembles the display list.
    `FeatureXmlWriter` is the `IFeatureXmlSource` every product uses: it
    writes the Part 9 §9-7 input from an `IPortrayalDataView` (see
    [Portrayal data view](#portrayal-data-view)).
    `SourceDocumentFeatureXmlSource` passes a dataset's source XML through
    instead, for catalogues whose rules match the encoding (S-411, through an
    input-form portrayal workaround).
  - `Pipelines.Vector.Lua.LuaRuleExecutor` (S-100 Part 9A) is one
    product-independent executor. Products supply their own parts through
    `ILuaDataProvider` and `ILuaDataProviderFactory` (the host bridge),
    `LuaContextParameterBinding` (mariner settings to context parameters),
    `IFeatureAnchorProvider` and `IDrawingInstructionTransform`. S-101, every
    GML product with a Lua catalogue (S-131 bundled) and the S-125 AtoN pass
    share the executor this way. `LuaContextParameterBindings` is the shared
    binding table, keyed by declared parameter id, so one table serves every
    product and edition.
- `VectorPipeline` takes the selected `IVectorRuleExecutor`, runs it, then
  filters by viewing group and display plane and sorts by priority. It
  contains no engine-specific code.
- `DrawingInstructionParser` parses Lua-emitted drawing instructions.
- `Part9DisplayListReader` parses the Part 9 display-list XML produced by the
  XSLT pipelines (S-124, S-129, S-421) into the same `DrawingInstruction`
  hierarchy that S-101's Lua pipeline emits, so one renderer handles both.
- `DrawingInstructionTextWriter` writes a display list as text, one
  instruction a line with only its non-default fields, so two lists can be
  compared with a text diff. Numbers are rounded to 10 decimal places, so
  last-digit differences between platforms don't show. The portrayal
  snapshot tests use it; it isn't read back.

### Portrayal data view

`IPortrayalDataView` (namespace `EncDotNet.S100.Pipelines.Vector.Portrayal`)
is a read-only view of a dataset's features, information types and spatial
objects. It has the shape of the data that the S-100 Part 9a portrayal rules
read through the Part 13 host functions, whatever the encoding, and holds no
copy of the data.

- Each feature and information type has an integer handle. Handles are dense,
  with features first. `GetCode` and `GetExternalId` return the type code and
  the dataset's own identifier, and `TryGetHandle` maps that identifier back.
- `GetSimpleAttribute` and `GetComplexAttributeCount` take a Part 13
  §13-8.2.1 attribute path, such as `"featureName:2"` or
  `"rhythmOfLight:1;sectorCharacteristics:1"`.
- `VisitAttributes` walks every attribute in encoded order for an
  `IPortrayalAttributeVisitor`: each simple value, and each complex attribute
  instance around its sub-attributes. `S100AttributeSet.Accept` does the walk
  for views over the GML attribute tree.
- `GetAssociations` returns `PortrayalAssociation` values: the kind, the
  association code, the role and the target handle.
- `GetSpatialAssociations`, `GetMasks`, `GetSpatial` and
  `GetFeaturesUsingSpatial` expose the spatial objects (S-100 Part 3 §3-6 and
  §3-8) as `SpatialRecord` subtypes keyed by `SpatialId` (`"RCNM:RCID"`):
  `SpatialPoint`, `SpatialMultiPoint`, `SpatialCurve`,
  `SpatialCompositeCurve` and `SpatialSurface`.

`GmlPortrayalDataView` implements the view over the shared GML model
(`IS100Feature`, `IS100InformationType`). A geometry instance that several
features share by `xlink:href` (S-100 Part 10b §10b-10.1.4) is one spatial
object used by all of them. A surface's rings and a curve's end points are
spatial objects of their own, as in ISO 8211 data. Records are built on first
use. GML encodes only an association's role (Part 10b §10b-11.4.1), so the
association code comes from `xlink:title` when present, otherwise from an
`IAssociationBindingResolver`; `FeatureCatalogue` implements it.
`S101PortrayalDataView` (in `EncDotNet.S100.Datasets.S101`) implements the
view over ISO 8211 records.

`FilteredPortrayalDataView` presents only some of another view's features,
renumbering the handles and dropping associations and spatial users that lead
to a left-out feature. `FilteredPortrayalDataView.Without(view, ids)` leaves
out the features with the given external identifiers; the vector processors
use it for the features a render doesn't draw (S-124 hidden parts, S-412
warnings not in force), so neither engine's rules see them.

`FeatureXmlWriter` writes the S-100 Part 9 §9-7 FeatureXML from any view to a
forward-only `XmlWriter` (`Write`). `GetFeatureXml` writes it straight into a
compact read-only node store and returns an `XPathNavigator` over it for the
XSLT engine. Nothing is serialised to text and parsed back, and nothing is
copied into a second tree:

- `<Dataset>` holds `<Points>` (each position once, `p1`, `p2`, … in feature
  order), `<Features>` and `<InformationTypes>`.
- A feature is an element named after its code with `id` and `primitive`
  (`Point`, `Curve`, `Surface` or `NoGeometry`, from its first spatial
  association), `<Point ref="…"/>` for each position (points and
  multi-points; curves in traversal order; the first surface's exterior
  ring), then its attributes and associations.
- Attributes are written as the view visits them: one element per value,
  nested elements for complex attributes. A complex attribute with no valued
  sub-attribute isn't written.
- Associations of features and information types are written generically as
  `<role featureRef="id"/>` or `<role informationRef="id"/>`, so rules resolve
  them with `/Dataset/Features/*[@id=$ref]` or
  `/Dataset/InformationTypes/*[@id=$ref]`.

```csharp
var view = new GmlPortrayalDataView(dataset.Features, dataset.InformationTypes);
var selection = portrayalCatalogue.SelectEngine();   // XSLT, entry rule main.xsl
var executor = new XsltRuleExecutor(new FeatureXmlWriter(view), portrayalCatalogue, selection.EntryRule);
```

### Lua host over the data view

`PortrayalLuaDataProvider` (namespace `EncDotNet.S100.Pipelines.Vector.Lua`)
is an `ILuaDataProvider` that implements the S-100 Part 13 host functions over
any `IPortrayalDataView`: data access (§13-8.2.1), type information
(§13-8.2.2), spatial access and `HostSpatialRelate` (§13-8.2.3) and
`HostPortrayalEmit` (Part 9a §9a-14.2). Every Lua portrayal runs on it: the
GML products' Lua path, the S-125 AtoN pass, and S-101, S-401 and S-57 over
`S101PortrayalDataView` (built by `S101LuaPortrayal` in
`EncDotNet.S100.Datasets.S101`).

- Lua sees a feature or information type as the number `handle + 1`, so
  features are `1` to `N` in dataset order. `HostPortrayalEmit` replaces the
  number with the view's external identifier (the `gml:id` for GML, the
  record id for S-101). `ILuaDataProvider.TryGetLuaFeatureId` maps an external
  identifier back to the number, so `LuaPortrayalSession.Portray` takes the
  identifiers drawing instructions carry.
- An association matches a rule's call when the role matches (if the rule
  names one) and the association code matches, or the role element is named
  after the association, or the catalogue binds no association to the role.
- Type information comes from an `ITypeInformationResolver`.
  `FeatureCatalogue` implements it, including attribute bindings inherited
  from supertypes (S-100 Part 5). The answers are `ObjectTypeInformation`,
  `SimpleAttributeInformation` and `ComplexAttributeInformation`.
- `PortrayalLuaShims` holds the Lua side of the host, which runs after
  `main.lua` for every Lua catalogue: `SpatialAssociationShim`,
  `HostGetSpatialShim`, `HostSpatialRelateShim` and `ContainsGuard`. A product
  passes extra post-load scripts, such as the engine-prelude portrayal
  workarounds that patch upstream rules, to the provider's constructor. A product that reads its data differently from how
  it is encoded, such as S-101's legacy feature names and water level
  adjustment, wraps the view in a decorator.
- The data and spatial host functions are compiled optimized at once
  (`MethodImplOptions.AggressiveOptimization`), as they are hot during a
  dataset's first portrayal.
- `HostSpatialRelate` evaluates the DE-9IM pattern `T*****FF*` with a surface
  as the first spatial, over the view's records. Other patterns raise a Lua
  error, so the rule falls back to Default symbology.

```csharp
var view = new GmlPortrayalDataView(dataset.Features, dataset.InformationTypes, featureCatalogue);
var selection = portrayalCatalogue.SelectEngine();   // Lua, entry rule main.lua
var executor = new LuaRuleExecutor(
    luaEngine,
    portrayalCatalogue,
    new PortrayalLuaDataProviderFactory(view, featureCatalogue),
    "S-131",
    LuaContextParameterBindings.All,
    entryFileName: selection.EntryRule.FileName);
```

Build the view once per dataset and a provider per render: the provider
collects the instructions the rules emit.

### Portrayal-instruction caching

`IPortrayalInstructionCache` (namespace
`EncDotNet.S100.Pipelines.Vector.Caching`) caches the `DrawingInstruction` list
that the vector pipeline produces. When you reopen a dataset you've portrayed
before, a cache hit skips the portrayal run, which for S-101 is a Lua run
taking several seconds.

- `GetOrCompute(key, factory)` returns the cached list or computes it.
- `InMemoryPortrayalInstructionCache` is a bounded LRU cache that holds list
  references.
- `DiskPortrayalInstructionCache` writes each list to a `.dlist` file with
  `DrawingInstructionSerializer`, in a kind of a `ContentStore` (see
  [Content store](#content-store)). A miss queues the write as a background job,
  and reads see it before it lands. A corrupt file or a
  `FormatVersion` mismatch counts as a miss, so a stale or partial file never
  breaks a render.
- You supply a key that captures every portrayal input. `S101DatasetProcessor`
  hashes the dataset bytes, the feature and portrayal catalogue content
  (including overrides and Lua rules) and the engine assembly versions.
- The cache stores the pipeline's final output, so a hit returns exactly the
  list a fresh run would produce.

### Dataset metadata

`DatasetMetadata` (namespace `EncDotNet.S100.Core`) is what every dataset
reader returns from its `ReadMetadata` path: the facts a host can get without a
full parse and portrayal.

- It has `Spec` (`SpecRef`), `Extent` (`BoundingBox?`), `HorizontalCrsEpsg`
  (`int?`), `DisplayScale` (`DisplayScaleRange?`) and `TimeCoverage`
  (`TimeCoverage?`).
- Only `Spec` is always set. A `null` optional value means it isn't available
  cheaply; load the dataset fully to get it.
- A host can use it to load a folder of datasets with no catalogue in phases:
  read every dataset's metadata, frame the viewport from the union of their
  extents, and load each dataset fully when it comes into view.
- `Gml.GmlDatasetMetadata.Create(specName, declaredEdition, features)` folds
  feature geometry into an extent for the GML products.

The `EncDotNet.S100.Core.Metadata` namespace caches metadata between sessions:

- `DatasetMetadataSerializer` writes a `DatasetMetadata` to a small versioned
  binary blob. A corrupt blob or a `FormatVersion` mismatch counts as a miss.
- `IDatasetMetadataCache` and `DiskDatasetMetadataCache` store one `.dmeta`
  file per dataset, keyed by the source file's last-write time and length.
  Any mismatch, or an unwritable or corrupt entry, is a miss and never breaks
  loading. Writes are atomic and the content store's budget bounds the cache,
  as for the portrayal-instruction cache.

### Time steps

A time-varying dataset's processor implements `ITimeAwareDatasetProcessor`
(namespace `EncDotNet.S100.Datasets.Pipelines`): its `AvailableTimes` and its
`TimeSemantics`, which say whether it draws its `Nearest` step, its step
`AtOrBefore` the map time, or the map time itself (`Continuous`), and for how
long a step stays valid.

`TimeStepSelector` applies that rule for any host, so the viewer's map and
`s100 tiles serve` draw the same step at the same time:

- `Select(steps, semantics, time)` returns the step drawn at `time`, or `null`
  when none is within the tolerance. A `Continuous` dataset gets the time
  itself, rounded down to the minute.
- `Select(steps, selection, tolerance, time)` takes the tolerance directly;
  pass `TimeSpan.MaxValue` to hold a step however far away.
- `ToleranceOf`, `TypicalStep` and `RangeOf` give the tolerance, the median
  interval between steps and the span in which the dataset draws.

### Content store

`ContentStore` (`EncDotNet.S100.Core.Caching`) is one disk store for every
cached asset kind: tiles, portrayal display lists, pattern clips, dataset
metadata and the like.

- **A folder per kind, a file per key.** `Open(name, shareBytes, options)`
  opens a kind under the store's root. A kind with a `FormatVersion` keeps its
  files in a `v<n>` folder and deletes the folders of other versions in the
  background, so a format change ignores every older entry at once.
- **One budget.** Each kind has a share of the store's budget, and the budget is
  their sum. A kind may grow past its share while the store is within budget.
  Over budget, the kinds furthest over their share give back their least
  recently used entries, down to 95% of the budget.
- **A running size index.** Each kind's folder is scanned once; after that,
  reads and writes keep an in-memory index of sizes and recency, so a write
  never lists the folder. It's rescanned when an eviction finds a file already
  gone, and at most every ten minutes.
- **IO.** `Write` writes through a temporary file and an atomic move.
  `QueueWrite` runs the write (and, given a producer, the encoding) as a
  background job on the work scheduler; until it lands, `Read` and `Contains`
  see the queued bytes. `ReadAsync` awaits the file read, so a scheduler job
  gives its worker back while it waits.
- **Empty markers.** A zero-byte entry means the producer had nothing to store;
  it reads back as `ContentState.Empty` without anything to decode.

### Validation

The `EncDotNet.S100.Validation` namespace has the product-independent types
for checking normative clauses against the typed data models:

- `IValidationRule<TModel>` is one rule. Its `SourceCheck` is the published
  check it implements (a `ValidationCheckReference`: standard, edition, check
  id and cited clause, such as S-58 Ed 8.0.0 check `1504a`), or `null`.
- `ValidationRuleSet<TModel>` runs a set of rules, collects every finding, and
  catches exceptions from individual rules.
- `ValidationFinding` has the rule id, severity, message, an optional
  `GeoPosition` or `BoundingBox`, a related feature id, the `FeatureType` and
  `Attribute` it's about (for grouping repeats), and `ExpectedBy`: the clause
  that says to expect the finding (for example S-65 Annex C §4.8.10),
  or `null`.
- `ValidationMessage` is a finding's message as an English sentence with its
  values apart. A rule writes it as an interpolated string and passes it to
  `ValidationFinding.Create`, which sets `Message` in English and
  `LocalizableMessage`, so a host can show the message in another language. A
  message or a `LocalizableText` can be a value of another message. `Join` makes
  a list of messages, `AnyOf` a choice (`1, 2 or 3`), and `Literal` text that is
  the same in every language.
- `ValidationSeverity` is ordered `Info < Warning < Error < Critical`; the top
  three are the S-58 / S-158 check classes.
- `ValidationReport` holds the findings. Its `Counts` (`ValidationCounts`)
  counts them by severity with expected findings apart, and `Fails(strict)`
  is `true` for an unexpected `Critical` or `Error` finding (or `Warning`,
  with `strict`). `Combine` joins reports into one. Its `Rules` (`ValidationRuleInfo`: id, description and
  source check) describe the rules that had findings, each once. Its
  `NotChecked` lists the checks that couldn't be made because the data don't
  have what they need, with the reason; they don't fail the report. A rule
  adds one with `ValidationContext.ReportNotChecked`.
- `ValidationFinding.RelatedDatasets` names the other datasets of a finding
  that compares several.
- `ValidationCatalogueCoverage` counts how many of a check catalogue's live
  checks a rule pack implements, by class (`ValidationCheckCount`), and lists
  the ids it doesn't. `S58Rules.CheckCoverage`,
  `S101DatasetRules.S158Part101CheckCoverage`,
  `S158Part100Rules.CheckCoverage`, `S158Part100GmlRules.CheckCoverage`,
  `S158Part100Hdf5Rules.CheckCoverage` and
  `S158Part100ExchangeSetRules.CheckCoverage` build one from the generated
  catalogues;
  `s100 validate --list-checks` prints them.
- `ValidationContext` carries `ReferenceTime`, an optional
  `IServiceProvider` for rules that look across datasets, and optional
  `AssociationBindings`: the feature catalogue the GML rules check
  associations against.
- `ValidationRuleBuilder` builds rules fluently:
  `RuleFor<T>("rule-id").WithSourceCheck(check).Check(predicate, message).Build()`, or
  `.Yield(producer)` for rules that return several findings.

The namespace also holds `S158Part100Checks`, the IHO S-158:100 Ed 1.0.0
generic S-100 check catalogue, generated by `tools/s158-100-checks`. It's
internal, shared with the rule packs through `InternalsVisibleTo`, and holds
facts only: each check's id, collection (data or product-specification
checks), `S158CheckClassification`, cited Parts and clauses, data quality
measure and editions, with no IHO message text. `S158Part100Checks.ForS101`
returns the data checks S-158:101 §5 applies to S-101: Parts 4a, 5/5a, 7,
10a, 11 and 17, without the arc, circle and spline checks. `ForParts` returns
the data checks that cite given Parts, such as `10c`; `Coverage` builds a rule
pack's `ValidationCatalogueCoverage`. Each check gives the `RuleId`,
`Severity` and source reference (`ToReference`) of the rule that implements it.

`S158Part98Checks` is the same for IHO S-158:98 Ed 1.0.0, the 18 checks on
data products used together, generated by `tools/s158-98-checks`. Each check
adds the products it names, what it reads (`S158Part98Input`) and the notes that
narrow it (`S158Part98Note`). `S158Part98LinkedTables` has the check list's
`dataDynamicity` codes and overlap tolerances. `S158Part98Rules` in
[`EncDotNet.S100.Datasets.Pipelines`](../EncDotNet.S100.Datasets.Pipelines/README.md#validate-datasets-together)
implements 12 of them, and `S158Part98ExchangeSetRules` in
[`EncDotNet.S100.ExchangeSets`](../EncDotNet.S100.ExchangeSets/README.md#check-the-catalogue-against-s-15898)
five.

`GmlGeometryReferenceRules.UnresolvedReferences` builds the
`{product}-GML-GEOM-REF` rule, such as `S127-GML-GEOM-REF`, that every GML rule
pack includes. It reports each geometry reference the reader couldn't resolve
as an error, naming the feature.

#### GML encoding checks

`S158Part100GmlRules.For` builds the IHO S-158:100 Ed 1.0.0 checks for S-100
Part 10b, which every GML rule pack includes. A GML reader calls
`GmlEncodingInspection.Inspect` on the XML before it resolves geometry
references, and keeps the result in the dataset's `Encoding`. The rules report
from it. A dataset built in memory has no `Encoding`, so it gets no findings
from them.

Rule ids are `S158-100-` plus the check id:

| Check | Severity | Checks | Older S-100 GML profile |
|---|---|---|---|
| `100_0163` | Error | No `gml:name`, `gml:description`, `gml:descriptionReference`, `gml:identifier` or `gml:metaDataProperty`. | Same |
| `100_0165` | Critical | A curve's `interpolation` is one the profile permits. | Same |
| `100_0166` | Warning | A geometry property has inline geometry or a reference, not both. | Same |
| `100_0167` | Critical | A `maskReference` names a spatial object in the dataset. | Same |
| `100_0168` | Critical | A `maskReference` has `xlink:role` `truncated` or `suppressed`. | Same |
| `100_0169` | Warning | A `maskReference` has no other attributes. | Same |
| `100_0170` | Error | A `maskReference` has the form `#` plus a `gml:id`. | Same |
| `100_0171` | Critical | Arcs and circles by centre point use the S-100 elements, and there are no GML 3.3 compact encodings. | Same |
| `100_0172` | Critical | An association's reference has the form `#` plus a `gml:id`. | Same |
| `100_0173` | Warning | An association's `xlink:arcrole` is an absolute IRI. | Same |
| `100_0174` | Warning | An association has no `xlink:show`, `xlink:actuate` or `xlink:type`. | Same |
| `100_0175` | Error | An association has an `xlink:title`. | Not checked |
| `100_0176` | Critical | The feature catalogue binds the association's role and title to the object. Needs `ValidationContext.AssociationBindings`. | Not checked |
| `100_0177` | Critical | A spatial object's `informationAssociation` has `xlink:arcrole` `data:` plus a role. | Not checked |
| `100_0178` | Critical | An association refers to a feature or information type in the dataset. | Same |
| `100_0179` | Critical | The identification header is present, complete and well formed. | Checked when present, for the Edition 4.0.0 fields |
| `100_0180` | Error | The envelope or every geometry has an `srsName`. | Same |
| `100_0181` | Critical | Every `srsName` is the same. | Different notations of one CRS are accepted |
| `100_0182` | Critical | Coordinate counts fit the CRS dimension, and a curve has at least two positions. | Same |
| `100_0183` | Critical | Coordinates are numbers, and within ±90° and ±180° in a geographic CRS. | Same |
| `100_0184` | Error | `srsName` is an OGC CRS URI, such as `http://www.opengis.net/def/crs/EPSG/0/4326`. | Not checked |
| `100_0185` | Critical | The root element is named `Dataset`. | Not checked |

The last column is for data in the older `s100gml/1.0` namespaces
(`GmlEncodingForm.S100Edition4`), such as S-421 Edition 1.0.0. Data that isn't
built on the S-100 profile (`GmlEncodingForm.NonS100`), such as the JCOMM form
of S-411, is checked only for `100_0182` and `100_0183`. An update dataset
isn't checked for `100_0167` and `100_0178`, because the object may be in the
base dataset.

`100_0164`, conformance to the product's XML schema, isn't implemented. See
`S158Part100GmlRules.NotImplemented`. The
[design note](../../docs/design/enc-validation-checks.md#46-s-158100-part-10b-layer-for-the-gml-products)
gives the reasons behind these choices.

#### Part 10c HDF5 checks

`S158Part100Hdf5Rules` implements the S-158:100 checks on S-100 Part 10c for
any HDF5 product. `Run` takes the `IHdf5File` and an `Hdf5ProductProfile`: the
product's editions, features, attributes and tables. `S102Hdf5Profile`,
`S104Hdf5Profile` and `S111Hdf5Profile` are the profiles in the product
packages. `NotImplemented` gives the reason for each check left out.

The rules read datatypes and names as well as values, through
`IHdf5Group.AttributeNames`, `TryGetAttributeType`, `TryGetDatasetType`,
`TryReadStringArray` and `TryReadCompoundRecords`. An `IHdf5Group` that
doesn't implement these gets no findings from the checks that need them.

#### Rule packs

Each product's rule pack lives in the `Validation/` folder of its
`EncDotNet.S100.Datasets.Sxxx` project.

- S-101, S-102, S-104, S-111, S-122, S-123, S-124, S-125, S-127, S-128, S-129,
  S-131, S-201, S-411, S-412 and S-421 ship a rule pack. S-57 delegates to the
  S-101 pack.
- S-401 (IEHG Inland ENC) is read and portrayed but has no rule pack. The S-101
  pack checks S-101 clauses and doesn't run against inland data, so
  `Validate()` reports that no rules are available.
- Rule packs for vector products read from a façade that follows the
  specification, not from the raw reader types. For S-101 that's
  `S101DatasetView`, `S101FeatureView` and `S101AttributeView`. Rule code then
  doesn't change if a typed data model replaces the reader types later.
- Coverage records have a `GroupPath` (`BathymetryCoverage.GroupPath` in S-102,
  `WaterLevelCoverage.GroupPath` in S-104). Rule packs use it as the
  `ValidationFinding.RelatedFeatureId` for each coverage.

[Custom catalogues and validation](../../docs/catalogues-and-validation.md)
shows how to run the bundled rules and write your own.

### Spec-version assessment

`SpecRef`, `CatalogueRef` and `SpecVersion` identify product specifications
and catalogues. `SpecCompatibility.Classify(declared, implemented)` compares
two editions (S-100 Edition 5.2.1 Part 2 §6).

`SpecVersionAssessment` compares a dataset's declared product-specification
edition with the editions the application supports.

- It doesn't compare against the feature or portrayal catalogue version. A
  catalogue declares only its own version, not the product-specification
  edition it targets, so that comparison would give false warnings.
- `IsWarning` is `true` only when the application supports an older edition on
  the same major version, or no edition on the declared major version.
- `BuildMessage()` returns the note to show the user.
- `Gml.GmlDatasetIdentification.ReadDeclaredEdition(root)` reads the declared
  edition from a GML dataset's
  `DatasetIdentificationInformation/productEdition` (S-100 GML 5.0 or the
  legacy 1.0 profile).

### Error codes

An `ErrorCode` is a kind of error with a fixed code such as `SND2102`, listed in
[Error codes](../../docs/error-codes.md). `Message` is English whatever the
thread's culture. `GetMessage(culture)` returns the text in a language you ask
for. An exception that has a code implements `ICodedException`, and its message
starts with the code.

`CodedError.From(exception)` gives any exception a code, including .NET's own
such as `FileNotFoundException`. Use it where an app would show an exception's
message:

```csharp
catch (Exception ex)
{
    var error = CodedError.From(ex);
    logger.LogError(ex, "{Error}", error);                  // English, with the code
    Show(error.Code.Id, error.GetMessage(language), error.Detail);
}
```

`FileErrors` has the codes for files, and `Unexpected` for everything else.
`ConnectionErrors` has those for live sources and downloads. For a failed
connection, use `ConnectionErrors.From(exception, address)`, which puts the
address in the text. To throw an error that has no exception type of its own, use
`CodedException`.

To add an error to a library:

1. Take the next free number in its area: 1xxx for files, 2xxx for permits and
   data protection, 3xxx for connections, 9xxx for anything else. Never reuse or renumber a code.
2. Add the English sentence to the library's `ErrorText.resx`, named by the
   code. It can have placeholders, which the exception's `ErrorValues` fill
   in. The translation workflow adds the other languages.
3. Define the `ErrorCode` beside the library's others, such as in
   `ProtectionErrors`.
4. Describe its cause and fix in `docs/error-codes.md`. A test fails if the
   entry is missing.

### Texts in other languages

A `LocalizableText` is a text a library words itself, such as the name of a row
in a pick report. `ToString()` is English whatever the thread's culture.
`GetText(culture)` returns the text in a language you ask for, or English when
there's no translation. A value in the text can be a `LocalizableText` too.

| Member | Text |
|--------|------|
| `PickAttribute.NameText` and `ValueText` | The name and the display value of a pick row. `Name` and `DisplayValue` are their English. |
| `FeatureInfo.FeatureTypeNameText`, `FeatureSummary.FeatureTypeNameText` | The name of a feature type that isn't in a catalogue. |
| `DynamicFeatureProperty.LocalizableLabel` and `LocalizableValue`, `DynamicFeatureDescription.LocalizableTitle` | A live source's pick rows. |
| `VerticalDatums.GetText(code)` | The name of a vertical datum (S-100 `verticalDatum`). |
| `LegendEntry.LabelText` | A legend row. `Label` is its English, and names the row. |
| `LegendCaptionText` and `LegendTitleText` of `CoverageSubLayerBase` and `VectorSubLayer` | The caption and the name of a sub-layer's legend. |
| `RouteFindingText.GetRestriction`, `GetCategory` and `GetHazardKind` (Navigation) | What an area restricts, its category and a hazard's kind, from their codes. |

They are `null` for names and values from a dataset or an official catalogue,
which stay as they are:

```csharp
var name = row.NameText?.GetText(language) ?? row.DisplayName;
var value = row.ValueText?.GetText(language) ?? row.DisplayText;
```

Words drawn on the chart, such as a storm's label, are in English unless you set
`RenderContext.Localize`, or `MapPresentationState.WithLocalize` for a map:

```csharp
var context = new RenderContext { Localize = text => text.GetText(language) };
```

To add a text, add the English to the library's `.resx` file, such as
`PickText.resx`, with a comment for the translators. The translation workflow
adds the other languages.

### Geodesy

`Wgs84Geodesy` (namespace `EncDotNet.S100.Geodesy`) measures distances and
bearings, solves the direct problem, and places points along geodesics and
rhumb lines on the WGS-84 ellipsoid. `GeodesicHelper` uses it to draw the
arcs and rays of augmented line geometry (S-100 Part 9A §11.5).

`GeoGeometry` (same namespace) does planar tests on `GeoPosition`s, treating
longitude and latitude as plane coordinates:

- `RingContains(ring, point)` and `Contains(exteriorRing, interiorRings, point)`
  (or a `SurfacePart`, or a list of them) test whether a position is inside a
  ring or a polygon with holes, by the even-odd rule. A point on an edge or
  vertex shared by two polygons is inside exactly one of them, so the areas of
  a tiling never both claim it.
- `Crossing(from, to, lineStart, lineEnd)` returns a `SegmentCrossing`: the
  fraction along each segment and the `LineSide` of the line that `from` was
  on, so a caller can tell which way a track crossed a line.
- `Intersects(surfaces, shape)` tests whether any part of an
  `S100FeatureGeometry` (its points, curves or polygon) lies inside or crosses
  the edge of any of the surfaces, or encloses one of them. A shape with no
  coordinates meets nothing. SoundCharts uses it to find the navigational
  warnings in a watch area.
- `Bounds(positions)` returns a `BoundingBox`. A box across the antimeridian
  has its west edge east of its east edge.

Each step along a ring or segment is taken the short way round, so shapes may
cross the antimeridian and longitudes may be in −180..180 or 0..360.

`Wgs84Geodesy` and `GeodesicHelper` are built on [GeographicLib.NET](https://github.com/noelex/GeographicLib.NET),
a C# port of Charles Karney's [GeographicLib](https://geographiclib.sourceforge.io/)
(MIT; see [THIRD-PARTY-NOTICES.md](../../THIRD-PARTY-NOTICES.md)).

### Shared types

- `IPortrayalCatalogue`, `ICrsTransform`, `ICrsTransformFactory`, `Viewport`,
  `BoundingBox`, `RgbaColor` and `ColorPalette` (namespace
  `EncDotNet.S100.Pipelines`).
- `MarinerSettings`: the S-100 Part 9 §4.2 mariner selections, including the
  four depth contours and S-101 portrayal options such as `FourShades`,
  `SimplifiedSymbols`, `RadarOverlay`, `SafetyHeight` and
  `PreferredLanguages`.
- `PreferredLanguages`: an ordered, value-equal list of ISO 639-2/T language
  codes for chart text. `PreferredLanguages.Of` and `TryParse` lower-case the
  codes, map the 20 ISO 639-2/B codes (such as `fre` and `ger`) to their /T
  forms, and drop repeats. `LanguageCodes` does the same for one code and says
  whether a code is a known language.
- `GmlGeometryStore` (namespace `EncDotNet.S100.Features`): the geometry
  instances of a GML dataset keyed by `gml:id`. Every GML reader calls
  `GmlGeometryStore.ResolveGeometryReferences(root)` before it parses geometry,
  so a geometry property given by reference (`xlink:href="#id"`, S-100 Part
  10b §10b-10.1.4) gets a copy of the referenced point, curve or surface. Inline
  geometry wins over a reference (§10b-11.3.1). It returns the references it
  can't resolve as `GmlUnresolvedGeometryReference` values; the readers keep
  them on the dataset's `UnresolvedGeometryReferences`.
- `GmlObjectReader` (namespace `EncDotNet.S100.Features`): the one GML
  parsing routine every GML product reader uses for the content of a feature
  or information type. `Read(element)` returns a `GmlObject` with the
  `gml:id`, the type code, the attributes as an `S100AttributeSet`, the
  associations as `GmlReference` values (one per role element, S-100 Part 10b
  §10b-11.4.1) and the geometry properties as `GmlSpatialAttribute` values
  (scale range, `maskReference` masks §10b-10.1.7, and spatial information
  associations §10b-11.3). It reads every element generically, so repeated,
  nested and unknown attributes are kept. A role element with inline content
  (an association class, §10b-8.4.1) is read as both a reference and a complex
  attribute. A wrapper around one S-100 GML leaf, such as
  `dateStart/S100:date`, reads as a simple attribute.
- `S100AttributeSet` and `S100Attribute`: the ordered attribute tree of a
  feature or information type (S-100 Part 3 §3-5.3), which
  `IS100Feature.Attributes` and `IS100InformationType.Attributes` return. The
  set keeps encoded order, every value of a repeated attribute and every level
  of nested complex attributes, empty values included. The convenience
  accessors (`GetValueOrDefault`, `TryGetValue`, `Contains`, `FirstValues`)
  take the first non-empty value of a top-level simple attribute; `GetValues`,
  `GetComplex`, `FirstComplex` and `ResolvePath` (S-100 Part 13 §13-6.2
  attribute paths) read the rest. An enumeration written with code and label
  (Part 10b §10b-8.2.4) has the code as its `Value` and the text as its
  `Label`; `GetLabelOrValue` prefers the text. `FromValues` builds a flat set
  from code/value pairs for non-GML features.
- `FeatureXmlWriter` writes the attribute tree into FeatureXML in encoded
  order: one element per value, nested elements for complex attributes,
  enumerations as codes. Attributes without a value aren't written.
- `DepthUnit` and `DepthFormatting`: culture-invariant conversion, formatting
  and parsing of depths in metres, feet, fathoms, and fathoms and feet.
- [`EncDotNet.S100.Crs.ProjNet`](../EncDotNet.S100.Crs.ProjNet/README.md)
  implements `ICrsTransformFactory`.

### Data-coverage geometry

`DataModel.CoverageArea` is the data-coverage footprint of a vector cell, in
EPSG:4326 latitude and longitude (S-100 Part 10b §6.2). It has an
`ExteriorRing` and optional `InteriorRings` (holes with no coverage). The S-101
and S-57 processors build it from `DataCoverage` surfaces with
`categoryOfCoverage = 1`. A host uses it to hide a coarser cell where a finer,
overlapping cell in the display band has coverage.

### Adjustable clock

`EncDotNet.S100.Timing.AdjustableTimeProvider` is a `TimeProvider` that can be
moved, paused and run at another speed. Give it to anything that takes a
`TimeProvider`, for example to replay a recording at four times its speed:

```csharp
using EncDotNet.S100.Timing;

var clock = new AdjustableTimeProvider(TimeProvider.System);
clock.SetNow(new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero));
clock.SetRate(4);
```

- `SetNow` and `Reset` jump: now changes, and no time passes. `Advance` lets
  time pass at once. `GetTimestamp` counts only time that passed.
- `Pause`, `Resume` and `SetRate` change how the clock runs. `IsRealTime` says
  whether it still tells the real time, and `Changed` when it was adjusted.
- Timers and `Task.Delay` follow the clock. Periodic timers never wait longer
  than their period in real time, so services that poll keep working while the
  clock is paused.

Keep the real clock for certificate checks, network timeouts and logs. A source
that takes one clock stamps what it receives with that one, and waits for the
network on `GetRealTime()`, which returns the real clock behind an adjusted one:

```csharp
await Task.Delay(retryDelay, timeProvider.GetRealTime(), cancellationToken);
```

### Dynamic feature sources

The `EncDotNet.S100.DynamicSources` namespace describes features that change
over time and are pushed to the host, such as own ship, AIS targets, route
previews and sensor overlays. They're drawn alongside static datasets. The
types don't depend on any graphics library.

- `IDynamicFeatureSource` provides a snapshot of features and a `Changed`
  event.
- `DynamicFeature` uses the same geometry vocabulary as the static vector
  pipeline: the `GeometryType` enum and `(Latitude, Longitude)` tuples.
- `DynamicMotion` adds motion to a moving point feature.
- `DynamicVesselGeometry` adds vessel dimensions: length, beam, and the CCRP
  and GPS-antenna offsets (IEC 62388). It matches the AIS type 5
  `dimA`/`dimB`/`dimC`/`dimD` fields. `Outline` gives the hull ring that
  renderers draw around the antenna at a heading, and `Contains` tests a
  position against it, so a pick inside the drawn hull finds the vessel.
- `DynamicSourceKind` says whether an AIS, position or sonar source is `Live`,
  `Simulated` or `Replayed`. Its metadata carries it.
- `DynamicSourceMetadata` carries `DisplayName` and `RendererKey`.
  `EncDotNet.S100.Renderers.Mapsui` uses the key to find the renderer. Its
  `Plane` (default `DynamicArrows`) and `WithinPlanePriority` say which S-98
  plane the source belongs to, for a host's layer stack.
- `IDynamicFeatureDescriber` is an optional capability: a source that
  implements it describes a feature for a pick report as a title and
  labelled values with units (`DynamicFeatureDescription`).
- `ITimeDependentDynamicSource` is an optional capability for a source whose
  features are values at a time and depend on what a map shows, such as
  predicted tide stations: `FeaturesAt(time, mapId)` gives the features in
  that map's view at any time, so each map draws them at its own portrayal
  time (S-98 §12.8.1) in its own view. The map id is
  `RenderContext.MapId`, which a host sets with
  `MapPresentationState.WithMapId`; a source that doesn't know the map uses
  its own view.
- `DynamicFeatureGeometryProvider` is an `IFeatureGeometryProvider` over
  dynamic features, so drawing instructions built for them (feature
  reference = id) go through the vector renderers.
- `DynamicFeaturesChanged` and `DynamicSourceChangeKind` describe a change.
- `DynamicFeatureTracker<TInbound>` helps adapters that age features out, such
  as AIS sleep and lost timers or stale-sensor styling.

[Dynamic feature sources](../../docs/design/dynamic-feature-source.md)
explains the design.

### Dynamic coverage sources

Also in `EncDotNet.S100.DynamicSources`, the graphics-agnostic live coverage
contract supports high-rate gridded sensor feeds (such as forward-looking sonar
bathymetry swaths) with incremental dirty-tile updates:

- `IDynamicCoverageSource` exposes tiled grid snapshots (`GetTileSnapshot`),
  point sampling (`Sample`), resident tile keys (`ActiveTileKeys`), and an
  incremental `Changed` event.
- `DynamicCoverageMetadata` and `DynamicCoverageVerticalReferenceKind` describe
  the grid CRS, cell/tile geometry, S-98 display plane (defaulting to
  `S98DisplayPlane.Bathymetry`, priority `100`), and vertical reference basis
  (`InstantaneousWaterline`, `VerticalDatum`, or `Unreduced`).
- `DynamicCoverageTileKey`, `DynamicCoverageTileSnapshot`,
  `DynamicCoverageCellSample`, and `DynamicCoverageChangedEventArgs` carry
  immutable per-tile depth/uncertainty/confidence/timestamp arrays and
  dirty/evicted tile notifications.

