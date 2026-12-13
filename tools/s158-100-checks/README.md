# S-158:100 check catalogue

This script generates the IHO S-158:100 Ed 1.0.0 check catalogue (the
generic validation checks for S-100 Ed 5.2.0 data) as C# in
`src/EncDotNet.S100.Core/Validation/S158Part100Checks.g.cs`. For each live
check it writes the id, Dev ID, collection, classification, standards
documents and Part numbers, clause reference, data quality measure,
editions, and whether the check is about arcs, circles or splines.

The check list has two sheets:

- `CollectionA`: 324 data checks, generated as
  `S158Part100Collection.DataChecks`.
- `CollectionB`: 88 checks on product specifications and their catalogues,
  generated as `S158Part100Collection.ProductSpecificationChecks`. They don't
  apply to data, but are kept so the catalogue is complete.

S-158:101 Ed 1.1.0 §5 applies the checks for Parts 4a, 5, 5a, 7, 10a, 11 and
17 to S-101, except the arc and spline checks. The script finds those by
matching the check message and description against
`ArcByCenterPoint`, `CircleByCenterPoint`, `CircularArc`, `spline` and the
ISO 8211 fields `CIPM`, `ARPM`, `PSPL` and `SPLI`, and prints the ids it
found. `S158Part100Checks.ForS101` applies the rule.

The generated file holds facts only. The check message, description and
solution are IHO text, which the IHO's copyright notice lets us reproduce only
with a permission number, so the script only tests that text and never
writes it. Rules write their own finding messages. Read the IHO text in the
check list.

The script stops with a message if a sheet's layout or a cell's wording is
one it doesn't know, rather than generating a wrong table.

## Regenerate

Regenerate the C# when a new edition of the check list is published:

```bash
gh api -H 'Accept: application/vnd.github.raw' 'repos/iho-ohi/S-100-Validation-Checks/contents/Documents/S-158-100/1.0.0/S-158_100_1_0_0_20250224_FairCopy.xlsx' > checks.xlsx
python3 -I tools/s158-100-checks/generate_cs.py checks.xlsx src/EncDotNet.S100.Core/Validation
```

The script needs [openpyxl](https://pypi.org/project/openpyxl/) and reads
the workbook with the shared reader in [`tools/s158-xlsx`](../s158-xlsx/README.md).
For a new edition, change `EDITION` and the header in the script and
`S158Part100Checks.Edition`, check the printed arc and spline ids, then
update the counts in `S158Part100CatalogueTests`.

Don't commit the `.xlsx`: it is an IHO publication.
