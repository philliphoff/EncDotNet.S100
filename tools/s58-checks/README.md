# S-58 check catalogue

These scripts generate two internal tables in
`src/EncDotNet.S100.Datasets.S57/Validation/` from IHO S-58 *ENC Validation
Checks* Ed 8.0.0 (October 2024):

- `S58Checks.cs`: every live check in §3.1–§3.5, with its id (including the
  letter suffix), section, class (C, E or W, §1.2), check message and the
  clause from the "Conformity to" column. Removed and renumbered checks are
  left out.
- `S58Check2000.cs`: the check 2000 table (§3.5), with the values allowed for
  each list or enumerated attribute on each object class, the `*` (all
  values), `#` (mandatory, unknown allowed) and `(#)` (mandatory, unknown
  prohibited) markers, and the "see check *n*" and "replaces check *n*"
  references.

The types they use are in `S58CheckTypes.cs`, which is written by hand. The
validation rules that use the tables come in later slices of #1823; see
`docs/design/enc-validation-checks.md` §4.2.

## Regenerate

The PDF is in
[iho-ohi/ENCWG-S58-ENC-Validation-Checks](https://github.com/iho-ohi/ENCWG-S58-ENC-Validation-Checks).
It's over 1 MB, so get it through the blob API, using the sha from the tree
listing:

```bash
gh api 'repos/iho-ohi/ENCWG-S58-ENC-Validation-Checks/git/trees/HEAD?recursive=1' --jq '.tree[] | select(.path|test("pdf$")) | "\(.sha) \(.path)"'
```

```bash
gh api repos/iho-ohi/ENCWG-S58-ENC-Validation-Checks/git/blobs/0d2707c12ae1602dae393707759a4687a502901c -H 'Accept: application/vnd.github.raw' > s58.pdf
```

```bash
pdftotext -layout s58.pdf s58.txt
```

```bash
python3 -I tools/s58-checks/extract_checks.py s58.txt > checks.tsv
```

```bash
python3 -I tools/s58-checks/extract_check2000.py s58.txt > check2000.tsv
```

```bash
python3 -I tools/s58-checks/generate_cs.py checks.tsv check2000.tsv src/EncDotNet.S100.Datasets.S57/Validation
```

`pdftotext` is part of Poppler. Don't commit the PDF or the text: they are IHO
publications. The generated files carry the IHO reproduction statement in
their header.

Both extract scripts print counts and any problems to stderr. Run
`dotnet test tests/EncDotNet.S100.Datasets.S57.Tests --filter S58CatalogueTests`
after regenerating; its counts and spot values need updating on a new edition.

## How the parsers work

**Check list.** Each section's rows start with a check number (`1`, `9a`,
`518 b`) at the left margin. The number must be greater than the previous one
in the section, which keeps numbers inside descriptions and embedded tables
from starting a row. The column edges come from the row's first line, or
from the next few lines when two columns on the first line run together with
one space. Each line is cut at those edges, and the cut snaps to a word edge.
When a row runs onto the next page, the page's indent can differ, so the
script works out the shift from the first line after the page break. Text
that doesn't start on a column edge is an embedded table (for example in
checks 566, 1663 and 1797): it isn't part of the message, and only an
unfinished clause carries on beside it. The class is the lone `C`, `E` or `W`
at the right, on the first line or a later one (check 20b).

**Check 2000.** An attribute row is an acronym and a code with no values. The
object class rows under it add the values, which can wrap onto the next line
or page; a wrapped list ends with `-`, and the continuation line holds only
values and markers.

## Results for Ed 8.0.0

- Check list: 552 live checks (143 C, 296 E, 113 W; §3.1 131, §3.2 93,
  §3.3 18, §3.4 309, §3.5 1), plus 78 removed and 18 renumbered rows that are
  left out. The design note's "about 565" was an estimate.
- Check 2000: 575 rows over 99 attributes. Every line in the table parses.

Rows the parser can't read correctly:

- Checks **1658**, **1659a**, **1665a** and **1721**: in the PDF text the
  message column runs into the next column with one space, so cutting at the
  column edge splits words between the message and the description or
  solution. The script reports these as "text runs across a column edge",
  and takes their messages from `MESSAGE_OVERRIDES` in `extract_checks.py`,
  transcribed from the PDF. Check that list again on a new edition.

No other rows are reported.

## Reproduction statement

S-58 allows reproduction for non-profit use with the IHO's attribution
statement, which the generated headers include. The statement's permission
number is still the IHO's placeholder (`Permission No ……./…`); fill it in
once the IHO Secretariat issues one.
