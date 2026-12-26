# Headless feature inspection and spatial queries

Non-visual consumers — route checkers, QA workers, ingestion pipelines, and MCP
tools — can inspect S-100 features, sample coverages, run spatial picks, and
query S-98 interoperability rules without pulling in Avalonia or Mapsui. This
guide explains the package dependency boundary for SkiaSharp, how to choose a
feature representation, and how to run headless spatial queries.

## Choose your dependency graph

EncDotNet.S100 separates **pure managed readers and models** from the
**multi-product pipeline and query layer**:

```mermaid
flowchart TB
  subgraph ZeroSkia["Zero-Skia pure managed packages"]
    Core["EncDotNet.S100.Core<br/>(DataModel, Validation, S-98 engine)"]
    Readers["EncDotNet.S100.Datasets.*<br/>(S101, S102, S104, S124, S57, ...)"]
    Support["Features, ExchangeSets, Specifications,<br/>Hdf5.PureHdf, Crs.ProjNet, Navigation"]
  end
  subgraph SkiaTier["Mapsui-free pipeline & query tier (pulls SkiaSharp)"]
    Pipelines["EncDotNet.S100.Datasets.Pipelines<br/>(IDatasetProcessor, FileDatasetCatalog, Query services)"]
    Facade["EncDotNet.S100<br/>(S100Dataset, BundledDatasetProcessorFactory, PngS100DatasetRenderer)"]
    Skia["EncDotNet.S100.Renderers.Skia<br/>(SkiaSharp, Svg.Skia)"]
  end
  Readers --> Core
  Support --> Core
  Pipelines --> Readers
  Pipelines --> Skia
  Facade --> Pipelines
```

| Tier | Packages to reference | Pulls in SkiaSharp? | What you get |
|---|---|---|---|
| **Zero-Skia pure managed** | `EncDotNet.S100.Core`, `EncDotNet.S100.Features`, `EncDotNet.S100.ExchangeSets`, `EncDotNet.S100.Specifications`, `EncDotNet.S100.Hdf5.PureHdf`, `EncDotNet.S100.Crs.ProjNet`, `EncDotNet.S100.Navigation`, and individual `EncDotNet.S100.Datasets.*` packages | **No** | Product readers, typed `DataModel` projections, `FeatureCatalogueReader` / `FeatureCatalogueDecoder`, `ExchangeSet` / `ExchangeSetVerifier`, product `*Rules.Default` validation, S-57 translators, `RouteChecker`, and the core S-98 `InteroperabilityAuthority`. Zero native graphics or font dependencies. |
| **Headless pipeline & spatial query** | `EncDotNet.S100` (or `EncDotNet.S100.Datasets.Pipelines` + `EncDotNet.S100.Crs.ProjNet` + `EncDotNet.S100.Scripting.LuaCSharp`) | **Yes** (transitively via `EncDotNet.S100.Renderers.Skia`) | Automatic product detection, `BundledDatasetProcessorFactory`, `IDatasetProcessor.HitTestFeatures`, `FileDatasetCatalog`, `IdentifyFeaturesService`, `SampleCoverageService`, `DescribeFeatureService`, and `S101ExchangeSetValidation`. No Mapsui or Avalonia dependency. |

`EncDotNet.S100.Datasets.Pipelines` references `EncDotNet.S100.Renderers.Skia`
because processors implement `IHeadlessImageRenderer`. If your service must
have zero native graphics binaries on disk, reference the zero-Skia packages
directly.

### Linux ARM64 and minimal container notes

If your executable or container references `EncDotNet.S100` or
`EncDotNet.S100.Datasets.Pipelines` and publishes for `linux-arm64`, swap the
default Linux SkiaSharp native package for the self-contained `NoDependencies`
variant in your executable `.csproj`:

```xml
<!-- In your executable app's .csproj -->
<ItemGroup>
  <PackageReference Include="SkiaSharp.NativeAssets.Linux" ExcludeAssets="all" />
  <PackageReference Include="SkiaSharp.NativeAssets.Linux.NoDependencies" />
</ItemGroup>
```

- The regular `SkiaSharp.NativeAssets.Linux` arm64 binary declares undefined
  `uuid_*` and `FT_Get_BDF_Property` symbols and aborts when `fontconfig` or
  `freetype` loads on Linux arm64 desktops or containers (see
  [issue #23](https://github.com/philliphoff/EncDotNet.S100/issues/23)).
- `SkiaSharp.NativeAssets.Linux.NoDependencies` runs on both `linux-x64` and
  `linux-arm64` without system `fontconfig` or `freetype`, and
  `EncDotNet.S100.Renderers.Skia` embeds a fallback font (`OpenSans-Regular.ttf`).
- Minimal Linux base images (such as Alpine or Debian slim) still need ICU
  installed for .NET globalization unless your application enables invariant
  globalization.

## Choose a feature representation

EncDotNet.S100 exposes dataset content at three levels of abstraction:

| Approach | Primary APIs | Skia-free? | Products | Best for |
|---|---|---|---|---|
| **Raw reader models** | `S101Dataset` + `S101VectorSource`, `S102DatasetReader`, `S104DatasetReader.ReadAny`, `S124Dataset.Features`, `S57Dataset` | Yes | All | Low-overhead batch parsing, direct access to ISO 8211 records, HDF5 arrays, or raw GML feature bags without loading a feature catalogue. |
| **Catalogue-decoded inspection** | `S100FeatureCatalogue.Bundled(spec)` (`EnumerateFeatures` → `FeatureSummary`, `GetFeature` → `FeatureInfo`), or `IDatasetProcessor.EnumerateFeatures()` / `GetFeatureInfoAt(ordinal)` | Uses `EncDotNet.S100` / `Pipelines` (or decode manually with `FeatureCatalogueDecoder` for zero-Skia) | All vector products (coverages have no features to enumerate) | Product-agnostic inspection, human-readable feature and attribute names, decoded listed values, pick sections (such as S-411 ice egg codes), and resolved external text files. |
| **Typed `DataModel` projections** | `EncDotNet.S100.DataModel` (shared types in `EncDotNet.S100.Core`) + `EncDotNet.S100.Datasets.Sxxx.DataModel` (`SxxxRoot.From(dataset, out diagnostics)`) | Yes | All 11 GML products (S-122, S-124, S-125, S-127, S-128, S-129, S-131, S-201, S-411, S-412, S-421) | Domain logic over strongly typed properties, parsed dates/numbers, and resolved `xlink:href` references with non-throwing `ProjectionDiagnostic` reporting. |

`EncDotNet.S100.DataModel` is a namespace inside `EncDotNet.S100.Core` (holding
`GeoPosition`, `ProjectionDiagnostic`, `AxisOrderAssessment`, and
`XlinkResolver`), not a separate NuGet package. Each GML product adds its own
typed root under `EncDotNet.S100.Datasets.Sxxx.DataModel`. S-101, S-401, S-57,
and the HDF5 coverage products (S-102, S-104, S-111) have no `DataModel`
projection; read them through their reader types.

See [Reading product data](reading-product-data.md) for per-encoding reader
examples and [Typed data models](typed-data-models.md) for the full list of
typed roots.

### Inspect features with a feature catalogue (facade)

`S100FeatureCatalogue.EnumerateFeatures(dataset)` returns lightweight
`FeatureSummary` entries (`FeatureRef`, `Ordinal`, `FeatureType`,
`FeatureTypeName`). Pass a `FeatureRef` to `GetFeature` to resolve full decoded
attributes (`FeatureInfo`):

```csharp
using EncDotNet.S100;
using EncDotNet.S100.Datasets.Pipelines;

using var dataset = S100Dataset.Open("path/to/chart.000");
using var catalogue = S100FeatureCatalogue.Bundled(dataset.Spec.Name);

foreach (FeatureSummary summary in catalogue.EnumerateFeatures(dataset).Take(10))
{
    FeatureInfo? info = catalogue.GetFeature(dataset, summary.FeatureRef);
    Console.WriteLine($"{summary.FeatureRef}: {info?.FeatureTypeName ?? summary.FeatureType}");
}
```

### Decode attributes without SkiaSharp

When you want zero SkiaSharp dependencies and still need feature catalogue
names and listed-value labels, pair a product reader with
`FeatureCatalogueManager` (`EncDotNet.S100.Features`) and `Specification`
(`EncDotNet.S100.Specifications`):

```csharp
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Features;
using EncDotNet.S100.Specifications;

using var catalogues = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
FeatureCatalogueDecoder? decoder = catalogues.GetDecoder("S-101");

S101Dataset cell = S101Dataset.Open("path/to/101AA00DS0019.000");
foreach (var feature in new S101VectorSource(cell).GetFeatures().Take(5))
{
    string typeName = decoder?.ResolveFeatureTypeName(feature.FeatureType) ?? feature.FeatureType;
    Console.WriteLine($"{feature.Id}: {typeName}");

    foreach (var (code, rawValue) in feature.Attributes)
    {
        string attrName = decoder?.ResolveAttributeName(code) ?? code;
        string valueText = rawValue?.ToString() ?? string.Empty;
        string display = decoder?.ResolveListedValue(code, valueText) ?? valueText;
        Console.WriteLine($"  {attrName}: {display}");
    }
}
```

## Run headless spatial picks and coverage sampling

You can pick features and sample coverages at a WGS 84 coordinate either on a
single `IDatasetProcessor` or across a multi-dataset catalog using the same
query services that back `s100 identify` and the MCP server.

### Single-dataset pick on `IDatasetProcessor`

Use `HitTestFeatures` for vector products and `GetCoverageInfo` for coverage
products (S-102, S-104, S-111, weather grids). Resolve vector hits with
`GetFeatureInfoAt(hit.Ordinal)` rather than `GetFeatureInfo(hit.FeatureRef)` so
duplicate producer IDs still resolve to the exact hit feature:

```csharp
using EncDotNet.S100;
using EncDotNet.S100.Datasets.Pipelines;

using var factory = BundledDatasetProcessorFactory.Create();
IDatasetProcessor processor = factory.CreateProcessorWithFilesystemUpdates("path/to/chart.000");
try
{
    IReadOnlyList<FeatureGeometryHit> hits =
        processor.HitTestFeatures(latitude: 47.6062, longitude: -122.3321, radiusMeters: 100);

    foreach (FeatureGeometryHit hit in hits)
    {
        FeatureInfo? info = processor.GetFeatureInfoAt(hit.Ordinal);
        Console.WriteLine(
            $"{hit.FeatureType} ({hit.Primitive}, inside={hit.Inside}, {hit.DistanceMeters:0.0} m): " +
            $"{info?.FeatureTypeName}");
    }
}
finally
{
    (processor as IDisposable)?.Dispose();
}
```

### Multi-dataset spatial queries with `FileDatasetCatalog`

`FileDatasetCatalog` (`EncDotNet.S100.Datasets.Pipelines.Catalog`) projects a
set of files into an immutable `IDatasetCatalog` snapshot (holding no open file
handles past `Build`). Pass it to `IdentifyFeaturesService`,
`DescribeFeatureService`, and `SampleCoverageService`
(`EncDotNet.S100.Datasets.Pipelines.Query`):

```csharp
using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Query;

string[] paths = ["path/to/chart.000", "path/to/bathymetry.h5", "path/to/waterlevel.h5"];
var inputs = paths
    .Select(path => (Path: path, Spec: DatasetPipelineFactory.DetectProductSpec(path)))
    .Where(item => item.Spec is not null)
    .Select(item => new FileDatasetInput(
        new DatasetId(Path.GetFileName(item.Path)),
        item.Spec!,
        item.Path))
    .ToList();

var transforms = new ProjNetCrsTransformFactory();
FileDatasetCatalog catalog = FileDatasetCatalog.Build(inputs, transforms);

// 1. Identify vector features at a point (area containment + point/curve radius).
var identify = new IdentifyFeaturesService(catalog);
ToolResult<IdentifyFeaturesResult> pick = await identify.InvokeAsync(
    new IdentifyFeaturesRequest(Latitude: 47.6062, Longitude: -122.3321, RadiusMeters: 75, IncludeAttributes: true));

if (pick.TryGetValue(out IdentifyFeaturesResult? pickResult))
{
    foreach (IdentifyMatch match in pickResult.Features)
    {
        Console.WriteLine($"{match.DatasetId.Value} {match.FeatureType} ({match.Containment})");
    }

    // 2. Inspect full JSON attributes and resolved xlinks for the top hit.
    if (pickResult.Features.FirstOrDefault() is { } top)
    {
        var describe = new DescribeFeatureService(catalog);
        ToolResult<DescribeFeatureResult> detail = await describe.InvokeAsync(
            new DescribeFeatureRequest(top.DatasetId, top.FeatureId, IncludeGeometry: false));
        if (detail.TryGetValue(out DescribeFeatureResult? described))
            Console.WriteLine($"{described.FeatureTypeName}: {described.Attributes}");
    }
}

// 3. Sample a coverage product (S-102, S-104, S-111, or weather grids).
var sampler = new SampleCoverageService(catalog, transforms);
ToolResult<SampleCoverageResult> depth = await sampler.InvokeAsync(
    new SampleCoverageRequest(new SpecRef("S-102", default), Latitude: 47.6062, Longitude: -122.3321));

if (depth.TryGetValue(out SampleCoverageResult? sample) && sample.Value is DepthSample s102)
{
    Console.WriteLine($"S-102 depth: {s102.DepthMeters:0.00} m (±{s102.UncertaintyMeters:0.00} m)");
}
```

To read a dataset inside an exchange set's ZIP archive, or through any other
`IAssetSource`, set `FileDatasetInput.SourceFile` to a `DatasetSourceFile` with
the source and the dataset's path in it. `Path` then only identifies the dataset
in messages.

Pass `new ProjNetCrsTransformFactory()` to both `FileDatasetCatalog.Build` and
`SampleCoverageService` so projected grids (such as UTM S-102 bathymetry) are
reprojected accurately between native metres and WGS 84 degrees.

## Query S-98 interoperability rules headlessly

The S-98 interoperability engine (`InteroperabilityAuthority`,
`LayerStackBuilder`, `S98DefaultRules`, and `S98DisplayPlane`) lives in
`EncDotNet.S100.Core` (namespace `EncDotNet.S100.Datasets.Pipelines.Interoperability`,
with `S98DisplayPlane` in `EncDotNet.S100.Interoperability`), so it has no
renderer or UI dependency. Seed it with `ProductRegistry.Default.DisplayPlanes`
(from `EncDotNet.S100.Datasets.Pipelines`) to query default display planes,
paint ordering, and active inter-product rules:

```csharp
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Pipelines;

var authority = new InteroperabilityAuthority(ProductRegistry.Default.DisplayPlanes);

S98DisplayPlane encAreaPlane = authority.GetDefaultPlane("S-101", "area");
S98DisplayPlane bathyPlane = authority.GetDefaultPlane("S-102");
S98DisplayPlane encLinePlane = authority.GetDefaultPlane("S-101", "line");
S98DisplayPlane warnPlane = authority.GetDefaultPlane("S-124");

Console.WriteLine($"S-101 area={encAreaPlane}, S-102={bathyPlane}, S-101 line={encLinePlane}, S-124={warnPlane}");

// Order sub-layers and apply the built-in S-98 inter-product rules (e.g. R-101-102-B).
IReadOnlyList<SubLayerStackItem> items =
[
    new(new SyntheticStackPayload("enc.area"), encAreaPlane, WithinPlanePriority: 0, SourceDatasetId: "enc-1", SourceFeatureType: "area")
    {
        SourceScaleDenominator = 22_000,
    },
    new(new SyntheticStackPayload("s102.depth"), bathyPlane, WithinPlanePriority: 0, SourceDatasetId: "bathy-1"),
    new(new SyntheticStackPayload("enc.line"), encLinePlane, WithinPlanePriority: 0, SourceDatasetId: "enc-1", SourceFeatureType: "line")
    {
        SourceScaleDenominator = 22_000,
    },
];

IReadOnlyList<SubLayerStackItem> sorted = authority.Sort(items);
IReadOnlyList<LoadedDatasetInfo> loaded =
[
    new("enc-1", "S-101", Active: true),
    new("bathy-1", "S-102", Active: true),
];

IReadOnlyList<SubLayerStackItem> resolved = authority.ApplyRules(
    sorted,
    loaded,
    MarinerSettings.Default,
    S98DefaultRules.Default);

foreach (SubLayerStackItem item in resolved)
    Console.WriteLine($"{item.Plane} ({item.SourceDatasetId}): {((SyntheticStackPayload)item.Payload).LayerKey}");
```

When you pass real `VectorStackPayload` / `CoverageStackPayload` items built
from `IVectorPortrayalSource.BuildVectorPortrayalAsync` and
`ICoveragePortrayalSource.BuildCoveragePortrayalAsync`, `ApplyRules` also
applies instruction-level suppression (such as `R-101-102-B`, suppressing S-101
depth shading and contours under S-102 bathymetry) and land-area clipping
(`R-101-104-B`).

## Next steps

- [Loading datasets](loading-datasets.md): entry points, asset sources,
  disposal ordering, and shared catalogue caching.
- [Validating datasets in C#](validation.md): single-dataset, exchange-set, and
  custom rule validation.
- [Reading product data](reading-product-data.md): per-encoding reader examples.
- [Typed data models](typed-data-models.md): every GML product's typed root and
  shared `EncDotNet.S100.DataModel` types.
- [S-98 interoperability](design/s98-interoperability.md): the design behind
  display planes and inter-product suppression.
