# EncDotNet.S100.Specifications

This package embeds the feature catalogues and portrayal catalogues for each
supported product, so an application can read and portray datasets without
asking its users to find and download catalogue files. Reference it when you
need a bundled catalogue directly, for example to start from it and override
part of it. The [`EncDotNet.S100`](../EncDotNet.S100/README.md) package uses it
for you.

## Install

```bash
dotnet add package EncDotNet.S100.Specifications
```

## Open a bundled catalogue

```csharp
using EncDotNet.S100.Core;
using EncDotNet.S100.Specifications;

// The bundled S-111 feature catalogue XML.
await using Stream fc = await Specification.OpenFeatureCatalogueAsync("S-111");

// An asset source over the bundled S-111 portrayal catalogue.
using IAssetSource pc = Specification.CreatePortrayalCatalogueSource("S-111");
```

## Open a specific catalogue version

Every product's catalogues are bundled per edition, and a product can bundle
more than one. The members without a version open the latest one; pass a
`SpecVersion` to open another:

```csharp
using EncDotNet.S100.Core;
using EncDotNet.S100.Specifications;

// Oldest first, for example [2.0.0, 2.1.0].
IReadOnlyList<SpecVersion> versions = Specification.GetCatalogueVersions("S-101");

using IAssetSource pc = Specification.CreatePortrayalCatalogueSource("S-101", new SpecVersion(2, 0, 0));
```

Asking for a version that isn't bundled throws
`BundledCatalogueNotFoundException`, which lists the versions that are. The
`Has*` and `TryOpen*` overloads return `false` or `null` instead.

Product names can be written with or without the hyphen (`"S-111"` or
`"S111"`).

## Main members

All members are on the static `Specification` class:

| Member | Returns |
|---|---|
| `AvailableSpecs` | The products with bundled content: S-101, S-102, S-104, S-111, S-122, S-123, S-124, S-125, S-127, S-128, S-129, S-131, S-201, S-401, S-411, S-412 and S-421. |
| `AvailableSpecRefs` | The same list as `SpecRef`s. Their version is `0.0.0`: folders record catalogue versions, not product specification editions. |
| `GetCatalogueVersions(productSpec)` | The catalogue editions bundled for a product, oldest first. |
| `GetLatestCatalogueVersion(productSpec)` | The last entry of `GetCatalogueVersions`, or `null`. |
| `OpenFeatureCatalogueAsync(productSpec)` | The feature catalogue XML as a stream. |
| `TryOpenFeatureCatalogue(productSpec)`, `TryOpenFeatureCatalogueAsync(productSpec)` | The feature catalogue XML, or `null` if there isn't one. |
| `HasFeatureCatalogue(productSpec)` | Whether a feature catalogue is bundled. |
| `CreateFeatureCatalogueSource(productSpec)` | An `IAssetSource` over the feature catalogue folder, cached in memory after the first read. Register it with `FeatureCatalogueManager.SetSource`. |
| `HasPortrayalCatalogue(productSpec)` | Whether a portrayal catalogue is bundled. |
| `CreatePortrayalCatalogueSource(productSpec)` | An `IAssetSource` over the portrayal catalogue folder, with each asset cached in memory after the first read. |

Each member that opens or checks a catalogue opens the latest bundled version,
and has an overload that takes a `SpecVersion`.

To choose which edition draws each dataset, use `CatalogueEditions` in
`EncDotNet.S100.Datasets.Pipelines`; see
[Custom catalogues and validation](../../docs/catalogues-and-validation.md),
which also covers using your own catalogues instead.

## Content layout

Each product has a folder under `content/`, named without the hyphen. Every
file under `content/` is embedded:

```text
content/
  S101/
    README.md
    2.0.0/
      fc/
        FeatureCatalogue.xml
      pc/
        portrayal_catalogue.xml
        ColorProfiles/
        Rules/
        Symbols/
        ...
    2.1.0/
      ...
  S102/
    README.md
    3.0.0/
      fc/
      pc/
  ...
```

Each product's catalogues are in one folder per edition (`M.m.c`), holding the
feature catalogue and portrayal catalogue for that edition. A folder's name
must match the `versionNumber` of its feature catalogue (S-100 Part 5); a test
checks this. The portrayal catalogue's own `version` can differ (S-127 2.0.0
ships portrayal catalogue 2.0, S-412 1.1.0 ships 1.0), so it is checked only
for products that bundle more than one edition. To add an edition, put it in a
new folder beside the existing ones: the newest folder becomes the default,
and the older ones can still be chosen per dataset.

`fc/FeatureCatalogue.xml` is the feature catalogue. `pc/` holds the portrayal
catalogue: its `portrayal_catalogue.xml` manifest and the folders it refers to,
such as `Rules/`, `Symbols/`, `LineStyles/`, `AreaFills/`, `ColorProfiles/`
and `Fonts/`. S-104 has no portrayal catalogue, so its `pc/` folder is empty.

Each product has a README with its editions, their source and any changes made
when they were copied:
[S-101](content/S101/README.md), [S-102](content/S102/README.md),
[S-104](content/S104/README.md), [S-111](content/S111/README.md),
[S-122](content/S122/README.md), [S-123](content/S123/README.md),
[S-124](content/S124/README.md),
[S-125](content/S125/README.md), [S-127](content/S127/README.md),
[S-128](content/S128/README.md), [S-129](content/S129/README.md),
[S-131](content/S131/README.md), [S-201](content/S201/README.md),
[S-401](content/S401/README.md), [S-411](content/S411/README.md),
[S-412](content/S412/README.md) and [S-421](content/S421/README.md).

Fonts bundled with the S-124, S-201 and S-421 portrayal catalogues are under
the Apache License 2.0; see
[`LICENSE-Fonts.txt`](https://github.com/philliphoff/EncDotNet.S100/blob/main/src/EncDotNet.S100.Specifications/LICENSE-Fonts.txt).
