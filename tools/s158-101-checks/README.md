# S-158:101 check catalogue

This script generates the IHO S-158:101 Ed 1.1.0 check catalogue (the
validation checks for S-101 Ed 2.0.0 ENCs) as C# in
`src/EncDotNet.S100.Datasets.S101/Validation/`:

- `S158Part101Checks.g.cs`: each live check's id, Dev ID, classification,
  message, standards documents, clause reference, data quality measure,
  editions and S-58 parent checks. Deleted checks are left out. The
  description and solution aren't copied; read them in the check list.
- `S158Part101LinkedTables.g.cs`: the eight linked tables (`101_1004`,
  `101_1116`, `101_1226`, `101_1236`, `101_1247`, `101_1261`, `101_1272`,
  `101_1324`) as typed lookups.

Feature and information type names in the linked tables are matched against
the bundled S-101 Feature Catalogue, ignoring case, spaces and hyphens, so
`Non-StandardWorkingDay` becomes `NonStandardWorkingDay`. `Pylon` maps to
`PylonBridgeSupport`. `MORFAC`, the S-57 mooring facility, has no single
S-101 type, so the script keeps it as written and prints a warning.

The script stops with a message if a sheet's layout or a cell's wording is
one it doesn't know, rather than generating a wrong table.

## Regenerate

Regenerate the C# when a new edition of the check list is published:

```bash
gh api -H 'Accept: application/vnd.github.raw' 'repos/iho-ohi/S-101-Validation/contents/Published%20versions/S-158%3A101%20edition%201.1.0/S-158-101_Validation_Checks_Ed_1.1.0.xlsx' > checks.xlsx
python3 -I tools/s158-101-checks/generate_cs.py checks.xlsx src/EncDotNet.S100.Specifications/content/S101/fc/FeatureCatalogue.xml src/EncDotNet.S100.Datasets.S101/Validation
```

The script needs [openpyxl](https://pypi.org/project/openpyxl/). For a new
edition, change `EDITION` in the script and `S158Part101Checks.Edition`, then
update the counts in `S158Part101CatalogueTests`.

Don't commit the `.xlsx`: it is an IHO publication. The generated files carry
the IHO's reproduction statement; its permission number is still to be
filled in.
