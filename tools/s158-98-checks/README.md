# S-158:98 check catalogue

This script generates the IHO S-158:98 Ed 1.0.0 check catalogue (the
validation checks for data products used together) as C# in
`src/EncDotNet.S100.Core/Validation/`:

- `S158Part98Checks.g.cs`: the 18 live checks of the `S-98 INTEROP` sheet.
  For each one it writes the id, Dev ID, classification, products, input,
  standards documents, clause reference, linked table, cited notes and
  editions.
- `S158Part98LinkedTables.g.cs`: the `dataDynamicity` codes from the
  `DataDynamicity` sheet, and two overlap tolerances. The first is the one for
  bounding boxes in `OverlapNotes` note 3. The second is the default for vector
  datasets in check `98_3003`.

The generated files hold facts only. The check message, description and
solution are IHO text, which the IHO's copyright notice lets us reproduce only
with a permission number, and so are the notes in `OverlapNotes` and `Datums`.
The script reads two kinds of fact out of that text: which note numbers a check
cites, and the two tolerances. Each note is a member of `S158Part98Note`, whose
summaries are our own words. Read the IHO text in the check list.

The `S-98 IC` sheet has no checks in this edition.

The script stops with a message if a cell's wording, a linked table or a
note is one it doesn't know, rather than generating a wrong table.

## Regenerate

Regenerate the C# when a new edition of the check list is published:

```bash
gh api -H 'Accept: application/vnd.github.raw' 'repos/iho-ohi/S-100-Validation-Checks/contents/Documents/S-158-98/1.0.0/S-158_98_1_0_0_20250224_FairCopy.xlsx' > checks.xlsx
python3 -I tools/s158-98-checks/generate_cs.py checks.xlsx src/EncDotNet.S100.Core/Validation
```

The script needs [openpyxl](https://pypi.org/project/openpyxl/) and reads
the workbook with the shared reader in [`tools/s158-xlsx`](../s158-xlsx/README.md).
For a new edition, change `EDITION` and the header in the script and
`S158Part98Checks.Edition`, then update the counts in
`S158Part98CatalogueTests`.

Don't commit the `.xlsx`: it is an IHO publication.
