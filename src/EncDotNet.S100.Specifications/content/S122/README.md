# S-122 bundled catalogues

This folder holds the S-122 Marine Protected Areas feature catalogue and portrayal catalogue,
one folder per edition. `Specification` opens the latest edition unless a
caller asks for another, and `CatalogueEditions` chooses one per dataset; see
the [Specifications README](../../README.md).

| Folder | Feature catalogue `versionNumber`, `versionDate` | Portrayal catalogue `version` |
|---|---|---|
| `2.0.0/` | 2.0.0, 2026-09-01 | 2.0.0 |

The files are copied unmodified from the upstream catalogues. Don't edit them
here: adapt them in the dataset library instead.

## 2.0.0

| Item | Value |
|---|---|
| Source | [iho-ohi/S-122-Product-Specification-Development](https://github.com/iho-ohi/S-122-Product-Specification-Development), tag `ed2.0.0`, commit `ecd79ffc51266865c4af1893ec35b1dad006fca5` |
| Feature catalogue | `2.0.0/fc/FeatureCatalogue.xml`, copied from upstream `FC/122_FC_2.0.0.20260901.xml` |
| Portrayal catalogue | `2.0.0/pc/`, copied from upstream `PC/2.0.0/` (without its empty `README.md`) |
| Portrayal catalogue `version` | 2.0.0 |
| Portrayal | Lua (S-100 Part 9a), entry rule `main.lua`. Day colour profile only. |

The files are byte-identical to the tagged commit, including the CRLF line
endings of the symbols, colour profile and `portrayal_catalogue.xml`.

This edition replaced a pre-release XSLT portrayal catalogue and the
2026-03-13 feature catalogue, which differed from the final one only in its
date and in IHO registry definition references.

Known upstream defects, left as they are:

- The rules add the `CHDATD01` and `INFORM01` symbols (in
  `S100Scripting.lua`), which the catalogue doesn't bundle.
- `ProcessNauticalInformation` looks for an `information` attribute, which
  S-122 `NauticalInformation` doesn't have (it has `textContent`).
- `TextPlacement.lua` is a stub that draws nothing.
- `portrayal_catalogue.xml` declares only viewing group 12210; the rules use
  21010, 31010, 31020, 31040, 36050 and the 900xx groups.
- `Default.lua` tests `PrimitiveType.Surface` twice; the second branch is
  unreachable.

## Add an edition

Put the new edition's files in a folder named after its feature catalogue's
`versionNumber`, beside this one, with `fc/FeatureCatalogue.xml` and the
portrayal catalogue under `pc/`. Add a row to the table above and a section
with its source. No code changes are needed: the newest folder becomes the
default, and the older ones stay selectable.
