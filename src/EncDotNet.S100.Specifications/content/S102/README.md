# S-102 bundled catalogues

This folder holds the S-102 Bathymetric Surface feature catalogue and portrayal catalogue,
one folder per edition. `Specification` opens the latest edition unless a
caller asks for another, and `CatalogueEditions` chooses one per dataset; see
the [Specifications README](../../README.md).

| Folder | Feature catalogue `versionNumber`, `versionDate` | Portrayal catalogue `version` |
|---|---|---|
| `3.0.0/` | 3.0.0, 2024-12-05 | 3.0.0 |

The files are copied unmodified from the upstream catalogues. Don't edit them
here: adapt them in the dataset library instead.

## 3.0.0

| Item | Value |
|---|---|
| Feature catalogue | `3.0.0/fc/FeatureCatalogue.xml` |
| Portrayal catalogue `version` | 3.0.0 |
| Portrayal | Lua coverage rules (`BathymetryCoverage.lua`), run by `S102PortrayalCatalogue`. |

The upstream repository and commit weren't recorded when this edition was
copied. Record them here when the edition is next refreshed.

## Add an edition

Put the new edition's files in a folder named after its feature catalogue's
`versionNumber`, beside this one, with `fc/FeatureCatalogue.xml` and the
portrayal catalogue under `pc/`. Add a row to the table above and a section
with its source. No code changes are needed: the newest folder becomes the
default, and the older ones stay selectable.
