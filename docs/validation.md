# Validating datasets in C#

EncDotNet.S100 validates individual datasets and full exchange sets against IHO
and product-specific rule packs. Use this guide to run validation from .NET
code, verify exchange sets, handle product-specific validation rules, and add
your own rules.

For the command-line wrapper over these same APIs, see
[`s100 validate`](cli.md#validate). For S-57 translation diagnostics alongside
S-58 validation, see [Bringing S-57 into the pipeline](s57-to-s101.md) and
[Converting S-101 to S-57](s101-to-s57.md).

## Validate a single dataset

Open any supported file with `S100Dataset.Open` and call `Validate()`. The
method runs the product's bundled rule pack against the parsed dataset and
caches the `ValidationReport` on the dataset:

```csharp
using EncDotNet.S100;
using EncDotNet.S100.Validation;

using var dataset = S100Dataset.Open("path/to/dataset.000");
ValidationReport? report = dataset.Validate();

if (report is null)
{
    Console.WriteLine($"No validation rule pack for {dataset.Spec}.");
    return;
}

ValidationCounts counts = report.Counts;
Console.WriteLine(
    $"{dataset.Spec}: {counts.Critical} critical, {counts.Error} error, " +
    $"{counts.Warning} warning, {counts.Info} info, {counts.Expected} expected");

foreach (ValidationFinding finding in report.FindingsOfSeverity(ValidationSeverity.Error))
{
    Console.WriteLine($"{finding.RuleId}: {finding.Message}");
}

if (report.Fails(strict: false))
{
    Console.WriteLine("Dataset failed validation.");
}
```

### Interpret `null`, `IsValid`, `Fails`, and severities

The validation API distinguishes four outcomes:

| Outcome | Check | Meaning |
|---|---|---|
| No rule pack | `report is null` | No validation rules exist for the product (S-401, AML, weather formats). This isn't a pass. |
| Clean pass | `report.IsValid` | Rules ran and produced no unexpected findings of any severity (`Counts.Unexpected == 0`). |
| Non-blocking findings | `!report.IsValid && !report.Fails(strict: false)` | Rules produced unexpected `Warning` or `Info` findings, with no unexpected `Critical` or `Error` findings. |
| Failing findings | `report.Fails(strict: false)` | At least one unexpected `Critical` or `Error` finding (`strict: true` also fails on unexpected `Warning` findings). |

`ValidationSeverity` values are ordered from least to most severe (`Info <
Warning < Error < Critical`), so you can filter with range comparisons as well
as `FindingsOfSeverity`:

```csharp
using EncDotNet.S100.Validation;

var blocking = report.Findings
    .Where(f => !f.IsExpected && f.Severity >= ValidationSeverity.Error);

var warningsAndAbove = report.Findings
    .Where(f => !f.IsExpected && f.Severity >= ValidationSeverity.Warning);
```

A finding with `ExpectedBy` set (`finding.IsExpected == true`) is an error that
a standard explicitly tells producers to ignore — for example, an S-58 check
2000 finding sanctioned by an S-65 Annex C clause on a converted S-101 cell.
Expected findings are counted in `Counts.Expected`, excluded from the severity
counts, and never cause `Fails()` or `IsValid` to fail.

> [!NOTE]
> `S100Dataset.Validate()` runs each dataset in isolation. For S-101 cells,
> that skips the S-158:101 checks that inspect raw file sizes, sequential
> update control fields, and exchange-set catalogue bounds. To run those checks
> too, pass `S101DatasetFiles` through `S101DatasetProcessor.Validate(context)`
> or validate the full exchange set with `S101ExchangeSetValidation`.

## Validate an exchange set

How you validate an exchange set depends on whether it is an S-100 exchange set
(`CATALOG.XML`, S-100 Part 17) or an S-57 / S-63 exchange set (`CATALOG.031`).
`S100ExchangeSet.OpenAsync` reads S-100 `CATALOG.XML` exchange sets only; it
doesn't open `CATALOG.031`.

### S-100 exchange set: per-dataset rules across all products

Use `S100ExchangeSet.OpenAsync` when an exchange set holds any mix of S-100
products (S-101, S-102, S-104, S-124, and so on). S-101 base cells and their
sequential updates in the set are grouped into one entry and opened with the
updates applied:

```csharp
using EncDotNet.S100;
using EncDotNet.S100.Validation;

await using var exchangeSet = await S100ExchangeSet.OpenAsync("path/to/exchange-set.zip");

foreach (var entry in exchangeSet.Datasets)
{
    S100Dataset dataset;
    try
    {
        dataset = await entry.OpenAsync();
    }
    catch (NotSupportedException ex)
    {
        Console.WriteLine($"Skipping {entry.Metadata.FileName}: {ex.Message}");
        continue;
    }

    using (dataset)
    {
        ValidationReport? report = dataset.Validate();
        string status = report switch
        {
            null => "no rules",
            { } r when r.Fails(strict: false) => $"FAILED ({r.Counts.Critical}C / {r.Counts.Error}E)",
            { } r when !r.IsValid => $"warnings ({r.Counts.Warning}W / {r.Counts.Info}I)",
            _ => "valid",
        };
        Console.WriteLine($"{entry.Metadata.FileName} ({dataset.Spec}): {status}");
    }
}
```

Dispose each `S100Dataset` before disposing the `S100ExchangeSet`, because the
datasets read lazily from the exchange set's underlying asset source.

### S-100 exchange set: Part 17 structure and metadata

`S158Part100ExchangeSetRules` runs the IHO S-158:100 checks of S-100 Part 17
and Part 15 on the exchange set as a whole: its folders and file names, the
catalogue's metadata, support files, update sequences and signatures. It
applies to every S-100 product. See
[Check an exchange set against S-158:100](../src/EncDotNet.S100.ExchangeSets/README.md#check-an-exchange-set-against-s-158100)
for the code, or run `s100 validate` on the exchange set.

### S-100 exchange set: datasets used together

`InteroperabilityDatasetSet.ReadAsync` reads the datasets of an exchange set, and
`S158Part98Rules` compares them (see
[Validate datasets together](#validate-datasets-together)).
`S158Part98ExchangeSetRules` has the S-158:98 checks that read only the
catalogue, support files and certificates. It takes the same
`ExchangeSetValidationView` as `S158Part100ExchangeSetRules`:

```csharp
using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines.Validation;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.ExchangeSets.Validation;
using EncDotNet.S100.Validation;

using var exchangeSet = await ExchangeSet.OpenAsync(FileSystemAssetSource.Create("media/S100_ROOT"));

var view = await ExchangeSetValidationView.ReadAsync(
    exchangeSet.Source, "CATALOG.XML", new ExchangeSetValidationOptions { RootFolderName = "S100_ROOT" });
ValidationReport catalogue = S158Part98ExchangeSetRules.Default.Run(view);

var transforms = new ProjNetCrsTransformFactory();
var set = await InteroperabilityDatasetSet.ReadAsync(exchangeSet, transforms);
ValidationReport datasets = S158Part98Rules.Default.Run(
    set, new ValidationContext { CrsTransformFactory = transforms });

foreach (var finding in catalogue.Findings.Concat(datasets.Findings))
    Console.WriteLine($"[{finding.Severity}] {finding.DatasetId} {finding.RuleId}: {finding.Message}");
```

### S-100 exchange set: Part 15 integrity and S-158:101 exchange-set checks

To verify S-100 Part 15 checksums and digital signatures, and to run the full
S-158:101 exchange-set, update, and ISO 8211 encoding checks on S-101 cells,
use `ExchangeSet`, `ExchangeSetVerifier`, and `S101ExchangeSetValidation`:

```csharp
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.Features;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.Validation;

// Open the exchange set (ExchangeSet takes ownership of the asset source).
var source = ZipAssetSource.Create("path/to/s101-exchange-set.zip");
using var exchangeSet = await ExchangeSet.OpenAsync(source, "CATALOG.XML");

// 1. Verify checksums and Part 15 signatures.
var verifier = new ExchangeSetVerifier();
ExchangeSetVerificationResult verification = await verifier.VerifyAsync(
    exchangeSet.Source,
    exchangeSet.Catalogue,
    new TrustAnchorOptions { AllowUntrustedCertificates = true });

Console.WriteLine($"Integrity verified: {verification.IntegrityVerified}");
Console.WriteLine($"All signatures valid: {verification.AllValid}");

// 2. Run S-158:100 and S-158:101 (including exchange-set, update, and encoding checks).
var cells = await S101ExchangeSetValidation.ReadAsync(exchangeSet);
if (cells.Count > 0)
{
    using var featureCatalogues = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
    ValidationReport report = S101ExchangeSetValidation.Validate(cells, featureCatalogues);

    foreach (var finding in report.Findings)
        Console.WriteLine($"[{finding.Severity}] {finding.DatasetId} {finding.RuleId}: {finding.Message}");
}
```

Pass `TrustedRoots` (loaded with `SchemeAdministratorRoots.LoadFile`) on
`TrustAnchorOptions` when you want signatures verified against a Scheme
Administrator root certificate; see
[Reading protected exchange sets](protected-exchange-sets.md).

### S-57 and S-63 exchange set (`CATALOG.031`)

For an S-57 or S-63 exchange set (a directory containing `CATALOG.031` or the
parent volume folder containing `ENC_ROOT/CATALOG.031`), use
`S57ExchangeSetVerification` for CRC integrity and `S58Rules.ValidateExchangeSet`
for the IHO S-58 Ed 8.0.0 §3.3 exchange-set checks, per-cell checks after
applying updates, update-step checks, and ISO 8211 encoding checks:

```csharp
using EncDotNet.S100.Datasets.S57;
using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.Validation;

string exchangeSetRoot = "path/to/ENC_ROOT";

// 1. Verify CATALOG.031 CRCs and file presence.
ExchangeSetVerificationResult integrity =
    await S57ExchangeSetVerification.VerifyAsync(exchangeSetRoot);
Console.WriteLine($"CRCs and files intact: {integrity.IntegrityVerified}");

// 2. Run S-58 §3.3 exchange-set checks, per-cell S-58 checks, update checks, and encoding checks.
ValidationReport report = S58Rules.ValidateExchangeSet(exchangeSetRoot);
foreach (var finding in report.Findings.Where(f => f.Severity >= ValidationSeverity.Error))
{
    Console.WriteLine($"[{finding.Severity}] {finding.DatasetId} {finding.RuleId}: {finding.Message}");
}
```

## Validate datasets together

`S158Part98Rules` runs the IHO S-158:98 checks of datasets used together, such as
the vertical datum of an S-102 surface against the sounding datum of the ENC
under it. Give it an `InteroperabilityDatasetSet` with the datasets to compare:

```csharp
using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Validation;
using EncDotNet.S100.Validation;

var transforms = new ProjNetCrsTransformFactory();
var catalog = FileDatasetCatalog.Build(
    [
        new FileDatasetInput(new DatasetId("enc"), "S-101", "101AA00TEST.000"),
        new FileDatasetInput(new DatasetId("depths"), "S-102", "102AA00TEST.h5"),
    ],
    transforms);

ValidationReport report = S158Part98Rules.Default.Run(
    new InteroperabilityDatasetSet
    {
        Datasets = [.. catalog.Datasets.Select(d => new InteroperabilityDataset { Dataset = d })],
    },
    new ValidationContext { CrsTransformFactory = transforms });

foreach (var finding in report.Findings)
{
    var others = string.Join(", ", finding.RelatedDatasets.Select(r => r.DatasetId));
    Console.WriteLine($"[{finding.Severity}] {finding.DatasetId} ({others}) {finding.RuleId}: {finding.Message}");
}

foreach (var notChecked in report.NotChecked)
    Console.WriteLine($"Not checked: {notChecked.RuleId}: {notChecked.Reason}");
```

- A finding's `DatasetId` is the dataset to look at first. `RelatedDatasets`
  names the others.
- `NotChecked` lists the checks that the data don't allow. It doesn't affect
  `IsValid` or `Fails`, so look at it before you take a report without findings
  as a pass.
- The set keeps every grid value in memory. Drop it after the run.

[The Datasets.Pipelines README](../src/EncDotNet.S100.Datasets.Pipelines/README.md#validate-datasets-together)
lists the checks.

## Validate a loose S-101 cell with its update files

When validating a loose S-101 cell outside an exchange set, use
`BundledDatasetProcessorFactory.CreateProcessorWithFilesystemUpdates` and pass
`S101DatasetFiles` through `S101DatasetProcessor.Validate(ValidationContext?)`
so the S-158:101 update, file-size, and encoding checks run:

```csharp
using EncDotNet.S100;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;

string basePath = "path/to/101AA00DS0001.000";
IReadOnlyList<string> updates = S101FilesystemUpdateDiscovery.FindSequentialUpdates(basePath);

var files = new S101DatasetFiles
{
    Base = new S101DatasetFile(Path.GetFileName(basePath), File.ReadAllBytes(basePath)),
    Updates = [.. updates.Select(u => new S101DatasetFile(Path.GetFileName(u), File.ReadAllBytes(u)))],
};

using var factory = BundledDatasetProcessorFactory.Create();
IDatasetProcessor processor = factory.CreateProcessorWithFilesystemUpdates(basePath);
try
{
    ValidationReport? report = processor is S101DatasetProcessor s101
        ? s101.Validate(new ValidationContext { Services = files })
        : processor.Validate();

    Console.WriteLine($"Fails: {report?.Fails(strict: false)} ({report?.Counts.Critical} critical)");
}
finally
{
    (processor as IDisposable)?.Dispose();
}
```

## Product-specific validation caveats

Each product's rule pack has execution nuances that matter when you call rules
directly or compare results between `S100Dataset.Validate()` and per-product
`*Rules.Default`:

| Product | Rule pack & target model | Rule ID prefixes | Execution caveats |
|---|---|---|---|
| **S-101** | `S101DatasetRules.Default` (includes `S158Part100Rules.Default`) on `S101DatasetView` | `S158-100-*`, `S158-101-*`, `S101-PROJ-PARSE`, `S101-READ` | `S100Dataset.Validate()` passes `context: null`, so file-size, update-control, and exchange-set checks (`101_0006`–`101_2020`) are skipped unless `S101DatasetFiles` is supplied via `ValidationContext.Services`. Calling `S101DatasetView.From(document, decoder: null)` skips feature-catalogue-dependent S-158:100 rules. Only context-free reports are cached on `S101DatasetProcessor`. |
| **S-102** | `S102DatasetRules.ValidateFile` on `IHdf5File` | `S158-100-*`, `S102-PROJ-AXIS`, `S102-PROJ-REOPEN` | The rules are the S-158:100 Part 10c checks (`S158Part100Hdf5Rules`) with `S102Hdf5Profile`. Projected grids (such as UTM) need `ValidationContext.CrsTransformFactory` (for example `new ProjNetCrsTransformFactory()`) to compare bounds in WGS 84. `S102DatasetProcessor.Validate()` opens the file again, supplies the factory, and appends `S102-PROJ-AXIS`. |
| **S-104** | `S104DatasetRules.ValidateFile` on `IHdf5File`; `S104DatasetRules.Default` on a gridded `S104Dataset` | `S158-100-*`, `S104-R-*`, `S104-PROJ-SCHEMA`, `S104-PROJ-UNSUPPORTED`, `S104-PROJ-AXIS`, `S104-PROJ-REOPEN` | `ValidateFile` runs the S-158:100 Part 10c checks on every data coding format. `Default` holds the product rules and accepts only grids (format 2). `S100Dataset.Validate()` and `S104DatasetProcessor.Validate()` run both. S-104 Edition 2.0.0 allows only format 2, so a station file always has a Critical `S158-100-100_0214` finding. |
| **S-111** | `S111SurfaceCurrentRules.ValidateFile` on `IHdf5File`; `S111SurfaceCurrentRules.Default` on a gridded `S111Dataset` | `S158-100-*`, `S111-R-*`, `S111-PROJ-SCHEMA`, `S111-PROJ-UNSUPPORTED`, `S111-PROJ-AXIS`, `S111-PROJ-REOPEN` | As for S-104: `ValidateFile` checks every data coding format, and `Default` only grids. `S111DatasetProcessor.Validate()` runs both. |
| **S-124** (and other GML products: S-122, S-123, S-125, S-127, S-128, S-129, S-131, S-201, S-412, S-421) | `S124NavigationalWarningRules.Default` on `S124NavigationalWarning` (and each product's `Sxxx*Rules.Default` on its typed `DataModel` root) | `S124-R-*` (`Sxxx-R-*`), `S158-100-*`, `Sxxx-GML-GEOM-REF`, plus processor `Sxxx-PROJ-AXIS` | Rules run on the projected typed model, not the raw GML feature bag. The [generic GML encoding checks](../src/EncDotNet.S100.Core/README.md#gml-encoding-checks) (`S158-100-*`) report what the reader found in the XML, so a dataset built in memory has none. Only the processors supply `ValidationContext.AssociationBindings`, which `S158-100-100_0176` needs. Problems found during projection (such as unparseable attributes) are reported in `out IReadOnlyList<ProjectionDiagnostic>` from `From(dataset, out diagnostics)` rather than in `ValidationReport`. If projection throws on an empty or rootless GML file, the processor returns `ValidationReport.Empty` instead of `null`. Processors also append `{product}-PROJ-AXIS` warnings for swapped or inconsistent axis order. |
| **S-401** | None | None | `S101DatasetProcessor.Validate()` returns `null` for native S-401 cells (`DSID`/`PRSP` declaring S-401) because IEHG S-158:401 is still a draft. If you want generic ISO 8211 and feature-catalogue checks on an S-401 cell today, run `S158Part100Rules.Default.Run(S101DatasetView.From(doc, s401Decoder))` directly. |
| **S-411** | `S411SeaIceRules.Default` on `S411SeaIceInventory` | `S411-R-*`, `S158-100-*`, `S411-GML-GEOM-REF`, `S411-PROJ-AXIS` | Same typed-model and axis-order behavior as the other GML products. The JCOMM form gets only the coordinate checks of `S158-100-*`. |
| **S-57** | `S58Rules.Default` on `EncDotNet.S57.S57Document` (`S58Rules.ValidateExchangeSet` for `CATALOG.031`) | `S58-*`, `S58-READ` | `S57DatasetProcessor.Validate()` runs native IHO S-58 Ed 8.0.0 checks on the raw S-57 document after updates; it doesn't validate the translated S-101 or S-401 document. For S-57 inland ENCs (`PRSP` = 10), `S58-547` and `S58-26b` skip non-IHO cells, but `S58-545` and `S58-546` check against the IHO object catalogue and flag inland 17000+ codes. See [Bringing S-57 into the pipeline](s57-to-s101.md#validate-a-cell). |
| **AML** and weather formats (`GRIB2`, `NetCDF`, `CAP`, `CODSUS`, `TC`) | None | None | `Validate()` returns `null`. |

## Extend a bundled rule pack with custom rules

Rule packs are immutable `ValidationRuleSet<TModel>` instances exposed through
each product's static `Default` property. Build organization-specific rules
with `ValidationRuleBuilder` (or by implementing `IValidationRule<TModel>`) and
compose them with `Add` and `Remove`:

```csharp
using EncDotNet.S100.Datasets.S124;
using EncDotNet.S100.Datasets.S124.DataModel;
using EncDotNet.S100.Datasets.S124.Validation;
using EncDotNet.S100.Validation;

IValidationRule<S124NavigationalWarning> requireGeneralArea =
    ValidationRuleBuilder.RuleFor<S124NavigationalWarning>("ORG-S124-1")
        .WithDescription("Every navigational warning must specify a general area.")
        .WithSeverity(ValidationSeverity.Error)
        .Check(warning => !string.IsNullOrWhiteSpace(warning.Preamble?.GeneralArea))
        .Build();

IValidationRule<S124NavigationalWarning> requirePartText =
    ValidationRuleBuilder.RuleFor<S124NavigationalWarning>("ORG-S124-2")
        .WithDescription("Every warning part should include warning information text.")
        .WithSeverity(ValidationSeverity.Warning)
        .Yield((warning, _) => warning.Parts
            .Where(part => string.IsNullOrWhiteSpace(part.WarningInformation))
            .Select(part => new ValidationFinding
            {
                RuleId = "ORG-S124-2",
                Severity = ValidationSeverity.Warning,
                Message = $"Part {part.Id} has no warning information text.",
                RelatedFeatureId = part.Id,
            }))
        .Build();

// Extend the bundled pack without mutating S124NavigationalWarningRules.Default.
ValidationRuleSet<S124NavigationalWarning> orgRules = S124NavigationalWarningRules.Default
    .Add(requireGeneralArea)
    .Add(requirePartText);

S124Dataset raw = S124Dataset.Open("path/to/navwarn.gml");
S124NavigationalWarning model = S124NavigationalWarning.From(raw, out var projectionDiagnostics);
ValidationReport report = orgRules.Run(model);

// Append the reader's axis-order check if you want parity with S100Dataset.Validate().
report = AxisOrderFindings.Append(report, raw.AxisOrder, "S-124")!;

foreach (var diag in projectionDiagnostics)
    Console.WriteLine($"[Projection {diag.Severity}] {diag.Code}: {diag.Message}");
foreach (var finding in report.Findings)
    Console.WriteLine($"[{finding.Severity}] {finding.RuleId}: {finding.Message}");
```

- Every bundled rule's `Description` is a title in English, and
  `ValidationReport.Rules` has it for the rules with findings. To show it in
  another language, call `RuleTitles.Of(rule).GetText(culture)`
  (`EncDotNet.S100.Datasets.Pipelines.Validation`). Your own rules' descriptions
  come back unchanged. Show the rule ID too: it's the same in every language.
- A finding's `Message` is in English. To show an S-101 or S-57 rule's message
  in another language, call `FindingMessages.Of(finding).GetText(culture)`
  (the same namespace). Other products' messages, and your own rules', come back
  in English.
- Start from `ValidationRuleSet<TModel>.Empty` instead of `Default` when you
  want to run only your own rules.
- Call `.Remove("RULE-ID")` to drop a bundled rule from your custom set.
- `ValidationRuleSet<TModel>.Run` evaluates every rule in the set; if a custom
  rule throws an exception, the runner records a `ValidationSeverity.Error`
  finding under that rule's `RuleId` and continues evaluating the remaining
  rules.
- Custom rule sets run directly against the product's model type (`S101DatasetView`,
  `S102Dataset`, `S104Dataset`, `S57Document`, or a GML typed `DataModel` root),
  not through `S100Dataset.Validate()`.

## Next steps

- [Bringing S-57 into the pipeline](s57-to-s101.md): S-58 validation, S-57 to
  S-101/S-401 translation, and `S57TranslationDiagnostics`.
- [Converting S-101 to S-57](s101-to-s57.md): reverse conversion and S-65
  Annex C expected Check 2000 findings.
- [Custom catalogues and validation](catalogues-and-validation.md): overriding
  feature and portrayal catalogues.
- [Headless feature inspection and spatial queries](headless-api.md): running
  validation, inspection, and queries in non-visual services.
