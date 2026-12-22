# S-101 bundled catalogues

This folder holds the IHO S-101 Electronic Navigational Chart feature
catalogue and portrayal catalogue, one folder per catalogue version.
`Specification` opens the latest version unless a caller asks for another;
see the [Specifications README](../../README.md).

| Folder | Feature catalogue | Portrayal catalogue |
|---|---|---|
| `2.0.0/` | 2.0.0, 2024-10-16 | 2.0.0 |
| `2.1.0/` | 2.1.0, 2026-03-27 | 2.1.0 |

The files are copied unmodified from the IHO repositories. Defects in the
upstream Lua rules are corrected at load time by the portrayal workarounds in
`S101PortrayalWorkarounds`, not by editing these files; see the
[S-101 dataset README](../../../EncDotNet.S100.Datasets.S101/README.md).

## Source

### 2.1.0

| Item | Value |
|---|---|
| Portrayal catalogue repository | <https://github.com/iho-ohi/S-101_Portrayal-Catalogue> |
| Portrayal catalogue release | `v2.1.0`, commit `05063500e898544c90078ab78a61efc72b7e62f3`: "v2.1.0 of S-101 PC submitted to IHO for use with FC 2.1.0" |
| Portrayal catalogue path | `PortrayalCatalog/` |
| Feature catalogue repository | <https://github.com/iho-ohi/S-101-Documentation-and-FC> (branch `main`; the repository has no releases) |
| Feature catalogue upstream file | `S-101FC/version 2.1.0/101_Feature_Catalogue_2.1.0.20260612_Unsigned.xml`, renamed to `fc/FeatureCatalogue.xml` |
| Feature catalogue edition | `versionNumber` 2.1.0, `versionDate` 2026-03-27 |
| Date copied | 2026-12-02 |

The feature catalogue is the later of the two unsigned 2.1.0 files in the
upstream folder (the other is dated 20260405). Replace it with the signed
catalogue once the IHO publishes one.

Only the files the portrayal catalogue's `portrayal_catalogue.xml` lists are
copied, as for 2.0.0.

### 2.0.0

The S-101 2.0.0 catalogues approved by IHO Member States (IHO CL 03/2025),
from the same repositories (portrayal catalogue release `v2.0.0`).

## Other files

`pc/rule-probes.json` in each version folder is not an upstream file. It holds
the chart reference's probe results for that version's catalogues, written by
`s100 reference probe --spec S-101` and keyed by the catalogues' hashes.
