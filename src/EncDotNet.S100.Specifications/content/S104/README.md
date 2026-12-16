# S-104 bundled catalogues

This folder holds the S-104 Water Level Information for Surface Navigation feature catalogue,
one folder per edition. `Specification` opens the latest edition unless a
caller asks for another, and `CatalogueEditions` chooses one per dataset; see
the [Specifications README](../../README.md).

| Folder | Feature catalogue `versionNumber`, `versionDate` | Portrayal catalogue `version` |
|---|---|---|
| `2.0.0/` | 2.0.0, 2024-05-30 | none |

The files are copied unmodified from the upstream catalogues. Don't edit them
here: adapt them in the dataset library instead.

## 2.0.0

| Item | Value |
|---|---|
| Feature catalogue | `2.0.0/fc/FeatureCatalogue.xml` |
| Portrayal catalogue | None |
| Portrayal | None: IHO publishes no S-104 portrayal catalogue, so the `pc/` folder holds only a `.gitkeep`. The library draws water levels itself. |

The upstream repository and commit weren't recorded when this edition was
copied. Record them here when the edition is next refreshed.

## Add an edition

Put the new edition's files in a folder named after its feature catalogue's
`versionNumber`, beside this one, with `fc/FeatureCatalogue.xml` and the
portrayal catalogue under `pc/`. Add a row to the table above and a section
with its source. No code changes are needed: the newest folder becomes the
default, and the older ones stay selectable.
