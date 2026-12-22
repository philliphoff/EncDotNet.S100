# S-411 bundled catalogues

This folder holds the S-411 Ice Information feature catalogue and portrayal catalogue,
one folder per edition. `Specification` opens the latest edition unless a
caller asks for another, and `CatalogueEditions` chooses one per dataset; see
the [Specifications README](../../README.md).

| Folder | Feature catalogue `versionNumber`, `versionDate` | Portrayal catalogue `version` |
|---|---|---|
| `1.2.1/` | 1.2.1, 2024-12-02 | 1.2.1 |

The files are copied unmodified from the upstream catalogues. Don't edit them
here: adapt them in the dataset library instead.

## 1.2.1

| Item | Value |
|---|---|
| Feature catalogue | `1.2.1/fc/FeatureCatalogue.xml` |
| Portrayal catalogue `version` | 1.2.1 |
| Portrayal | XSLT. Its `mainRule` is replaced at load time by the adapter in `EncDotNet.S100.Datasets.S411/Adapter`, through the `s411.adapter-main-rule` portrayal workaround. |

The upstream repository and commit weren't recorded when this edition was
copied. Record them here when the edition is next refreshed.

## Add an edition

Put the new edition's files in a folder named after its feature catalogue's
`versionNumber`, beside this one, with `fc/FeatureCatalogue.xml` and the
portrayal catalogue under `pc/`. Add a row to the table above and a section
with its source. No code changes are needed: the newest folder becomes the
default, and the older ones stay selectable.
