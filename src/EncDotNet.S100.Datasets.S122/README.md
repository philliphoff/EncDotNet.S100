# EncDotNet.S100.Datasets.S122

`EncDotNet.S100.Datasets.S122` reads [IHO S-122](https://iho.int/en/s-122)
Marine Protected Areas datasets: GML files (S-100 Part 10b) that describe
marine protected areas, restricted areas, vessel traffic service areas and
related zones. It parses a dataset into features and information types,
projects it into a typed model, validates it, and loads the S-122 portrayal
catalogue. Reference it when you need typed access to S-122 data or its
validation rules. To open and render any product, including S-122, use the
[`EncDotNet.S100`](../EncDotNet.S100/README.md) package, which includes this
one.

## Install

```bash
dotnet add package EncDotNet.S100.Datasets.S122
```

## Read a dataset

Open the dataset, then project it into the typed model:

```csharp
using EncDotNet.S100.Datasets.S122;
using EncDotNet.S100.Datasets.S122.DataModel;

var dataset = S122Dataset.Open("path/to/dataset.gml");
var typed = S122MarineProtectedAreaDataset.From(dataset, out var diagnostics);

foreach (var mpa in typed.MarineProtectedAreas)
{
    Console.WriteLine($"{mpa.Id}: category {mpa.CategoryOfMarineProtectedArea}, designation {mpa.Designation}");

    foreach (var infoRef in mpa.InformationReferences)
        Console.WriteLine($"  {infoRef.Role}: {infoRef.Target.TypeCode} {infoRef.Target.Id}");
}

foreach (var diagnostic in diagnostics)
    Console.WriteLine($"[{diagnostic.Severity}] {diagnostic.Code}: {diagnostic.Message}");
```

## Main types

- **`S122Dataset`**: the parsed dataset, with its features, information types
  and dataset identification. `Open` takes a path or a stream.
  `ReadMetadata` (static, for a path or stream, or on an open dataset) returns
  the declared product specification and the WGS 84 extent of the feature
  geometry without running portrayal. The extent is `null` when no feature has
  geometry.
- **`S122Feature`**: a feature with its type code, geometry, attributes
  (`S100AttributeSet`, with repeated values and nested complex attributes
  kept) and references (`GmlReference`). The geometry kind is the shared
  `S100GeometryType` enum from `EncDotNet.S100.Core`.
- **`S122InformationType`**: an information type without geometry, such as
  `Authority`, `Regulations` or `SpatialQuality`.
- **`S122MarineProtectedAreaDataset`**: the typed model. See
  [Typed data model](#typed-data-model).
- **`S122MarineProtectedAreaRules`**: the validation rule set. See
  [Validate](#validate).
- The portrayal catalogue is the product-neutral `VectorPortrayalCatalogue`
  (`EncDotNet.S100.Portrayals`): it loads the catalogue's rules,
  symbols, line styles, area fills and colour palettes, and the processor runs
  whichever engine its rule files use (XSLT, S-100 Part 9; or Lua, Part 9a).

The reader extracts the features `MarineProtectedArea`, `RestrictedArea`,
`VesselTrafficServiceArea`, `DataCoverage`, `InformationArea`,
`QualityOfNonBathymetricData` and `TextPlacement`.

## Typed data model

`S122MarineProtectedAreaDataset`, in the
`EncDotNet.S100.Datasets.S122.DataModel` namespace, is a read-only projection of
`S122Dataset` with typed features and information types. It's built on the
shared typed-model types in the `EncDotNet.S100.DataModel` namespace
(`XlinkResolver`, `ProjectionContext`, `GeoPosition`, `AttributeParser`,
`ExtraAttributes`). The portrayal pipeline doesn't use it; it reads
`S122Dataset` directly.

- `MarineProtectedAreas`, `RestrictedAreas` and `VesselTrafficServiceAreas`
  list the typed features of each kind.
- `xlink:href` associations, such as `theAuthority`, `theInformation` and
  `theCartographicText`, resolve to typed `S122InformationReference` and
  `S122FeatureReference` records. Every typed object also keeps its raw
  `GmlReference` list, so you can read the role, arcrole and href as encoded.
- Feature and information types the model doesn't recognize become
  `S122OtherFeature` and `S122OtherInformationType`, so data from later
  catalogue editions isn't lost.
- `From` throws only when the dataset has no features and no information
  types. Everything else, such as an unresolved xlink or an attribute that
  doesn't parse, becomes a `ProjectionDiagnostic`.

## Validate

`S122MarineProtectedAreaRules`, in the `EncDotNet.S100.Datasets.S122.Validation`
namespace, is the default rule set for the typed model. It's built on the
validation types in the `EncDotNet.S100.Validation` namespace
(`IValidationRule<TModel>`, `ValidationRuleSet<TModel>`, `ValidationFinding`,
`ValidationSeverity`). The `EncDotNet.S100` package's `dataset.Validate()` runs
the same rule set.

```csharp
using EncDotNet.S100.Datasets.S122;
using EncDotNet.S100.Datasets.S122.DataModel;
using EncDotNet.S100.Datasets.S122.Validation;

var dataset = S122Dataset.Open("path/to/dataset.gml");
var typed = S122MarineProtectedAreaDataset.From(dataset, out _);
var report = S122MarineProtectedAreaRules.Validate(typed);

foreach (var finding in report.Findings)
    Console.WriteLine($"[{finding.Severity}] {finding.RuleId}: {finding.Message}");
```

| Rule ID | Severity | Checks |
|---|---|---|
| `S122-R-3.1` | Warning | Features that declare a point, curve or surface geometry have coordinates. |
| `S122-R-5.1` | Error | Surface features have a closed exterior ring (at least four coordinates, first equal to last). |
| `S122-R-6.1` | Error | Feature `gml:id` values are unique within the dataset. |
| `S122-R-6.2` | Error | Information type `gml:id` values are unique within the dataset. |
| `S122-R-7.1` | Warning | `scaleMinimum`, when present, is a positive denominator (at least 1). |
| `S122-R-9.1` | Warning | `productIdentifier`, when present, starts with `S-122`. |
| `S122-GML-GEOM-REF` | Error | A geometry property given by reference (`xlink:href="#id"`) names a geometry in the dataset (S-100 Part 10b §10b-10.1.4). The reader copies every geometry it can resolve into the referencing feature; this rule reports the others, whose features have no geometry. |
| `S158-100-100_nnnn` | Critical, Error or Warning | The generic GML checks of IHO S-158:100 Part 10b, listed in the [Core README](../EncDotNet.S100.Core/README.md#gml-encoding-checks). |

The generic checks replace a rule this pack had: `S122-R-4.1` is now
`S158-100-100_0183`.

The rules check one dataset at a time. Cross-dataset checks, such as an S-122
restricted area that overlaps an S-101 routing zone, aren't included. A
rule that needs other datasets would reach them through
`ValidationContext.Services`.

## Portrayal

The bundled S-122 portrayal catalogue (edition 2.0.0) is the upstream Lua
catalogue (S-100 Part 9a): `main.lua` dispatches each feature to the rule
file named after its type code, and `Default.lua` draws a feature whose rule
fails. The S-122 dataset processor in `EncDotNet.S100.Datasets.Pipelines` runs
it through the generic Lua host, `PortrayalLuaDataProvider` over
`GmlPortrayalDataView` (both in `EncDotNet.S100.Core`). There's no
S-122-specific portrayal code. The processor needs an `ILuaEngine`; the
product registration passes the factory's engine.

The rules draw each area's boundary as a dashed `CHGRN` line, with the
`MPAPoint`, `MPAInfare` or `MPAVTS` symbol for marine protected areas,
information areas and vessel traffic service areas. They draw no area fills.
`DataCoverage` and `QualityOfNonBathymetricData` produce null instructions,
and `TextPlacement` draws nothing yet (its rule is a stub upstream). A feature
name with `nameUsage` 1 is drawn as text, and a feature with a
`fixedDateRange` or `periodicDateRange` gets that date range on its drawing
instructions.

> [!NOTE]
> The shared rules add the `CHDATD01` (date-dependent) and `INFORM01`
> (nautical information) symbols, which the S-122 catalogue doesn't bundle,
> so those symbols aren't drawn. `INFORM01` never appears for S-122 data in
> any case: the rules look for an `information` attribute, and S-122
> `NauticalInformation` carries `textContent` instead.

> [!NOTE]
> Only the Day palette is available for S-122. The bundled catalogue's
> `colorProfile.xml` defines a `Day` palette and no others, although its
> `Symbols/` folder includes dusk and night stylesheets. Calling
> `SwitchPaletteAsync` with `Dusk` or `Night` leaves `ActivePalette` set to
> Day, so S-122 data keeps its day colours in dusk and night display.

## Encoding notes

- Coordinates in `<gml:pos>` and `<gml:posList>` are latitude then longitude
  for `EPSG:4326` (S-100 Part 10b).
- **Longitude-first coordinates.** Some producers, such as the UKHO trial
  dataset `GBNPI12200002045.gml`, write `<gml:posList>` as longitude then
  latitude while keeping the `<gml:Envelope>` corners as latitude then
  longitude. The reader runs the shared axis-order check, which finds this
  dataset swapped against its envelope and reads every position longitude
  first. `S122Dataset.AxisOrder` reports the result, and validation reports it
  as `S122-PROJ-AXIS`. See [Check the axis order](../../docs/reading-product-data.md#check-the-axis-order).
- **Commas in `posList`.** GML 3.2 allows only whitespace between values in
  `<gml:posList>`, but some producers write `lon,lat lon,lat` pairs (the older
  `gml:coordinates` style). The reader accepts both whitespace and commas as
  separators.
- The reader accepts the `s100gml` namespaces used across S-122 sample
  releases (`http://www.iho.int/s100gml/1.0`,
  `http://www.iho.int/S100/profile/s100gml/1.0` and
  `http://www.iho.int/s100gml/5.0`). For any other namespace, it looks for one
  among the document's namespace declarations.
- The reader accepts both the standard `<member>` and `<imember>` wrappers and
  the `<members>` and `<imembers>` containers that some sample datasets use.

## See also

- [Loading datasets](../../docs/loading-datasets.md): open files, folders, ZIPs
  and exchange sets through the `EncDotNet.S100` package.
- [Reading product data](../../docs/reading-product-data.md): features,
  information types and typed models for each product.
- [Typed data models](../../docs/typed-data-models.md): the typed
  root for each product and the shared diagnostic codes.
- [Custom catalogues and validation](../../docs/catalogues-and-validation.md):
  run the bundled rules and add your own.
