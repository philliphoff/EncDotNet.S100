#### Agent guidance

For a dataset, this command runs the product's available normative rule pack.
For an S-100 directory, `CATALOG.XML`, or ZIP (with the catalogue at the top or
in an `S100_ROOT` folder) it verifies exchange-set integrity and signatures,
then runs the IHO S-158:100 checks of S-100 Parts 15 and 17 on the exchange set,
whatever its products; the findings are under `validation`. An unsigned set, or
one with no `CATALOG.SIGN`, has Critical findings and exits `6`; use
`--suppress` to accept them. A catalogue that can't be read is a `100_0300`
finding with `valid` false. For `CATALOG.031` it verifies S-57/S-63 integrity,
then runs the IHO S-58 checks: the §3.3 exchange-set checks and the per-cell
pack on every base cell with its updates applied. The JSON report has them
under `validation`, and each finding's `datasetId` is the file's catalogue
path. The S-101 cells of an S-100 exchange set are likewise checked against
S-158:101 with their updates and catalogue metadata, under `validation`. An
S-101 cell on its own is checked with its update files unless `--no-updates`.

Pass several dataset files to check each one and then compare them with the IHO
S-158:98 checks of datasets used together (vertical datums, overlaps, and S-102,
S-104 and S-111 values against the ENC). The JSON report is the single-dataset
shape with `specification` `S-100`, no `edition`, and a `datasets` array. An S-100 exchange set's
datasets are compared by default too; it can't be mixed with other files.
Leave the comparison out with `--suppress "S158-98-*"`. In these findings
`datasetId` is the dataset to look at first and `relatedDatasets` names the
others. `notChecked` lists the checks the data don't allow, each with `ruleId`,
`reason` and `datasetIds`; it never affects the exit code, so read it before
reporting that datasets fit together.

Exchange-set JSON includes each file's aggregate signature outcome and an
ordered `signatures` array with the Part 15 signature form, outcome, structured
failure reason, and detail for every declared signature.

A protected dataset is signed over its unencrypted bytes, so it fails with
`Error` unless `--hardware-id-file` and a permit open it.

Prefer `--format json` when consuming findings programmatically. Findings have
four severities: `Critical`, `Error`, `Warning` and `Info` (Critical, Error and
Warning are the S-58 and S-158 check classes). Exit code `6` means retained
findings failed the policy: critical and error findings normally fail, and
warnings also fail with `--strict`. A finding with `expectedBy` set (for
example `S-65 Annex C §4.8.10` on converter output) is one a standard says to
expect: it's reported, counted under `counts.expected` instead of its
severity, and never fails. `--suppress` removes matching rule IDs from both the
report and exit-code calculation; use it only for explicitly accepted findings.

When the caller can read files more easily than it can capture standard
output, pass `--output <PATH>`: the report (text or JSON, including the JSON
error payload) goes to that file, missing folders are created, an existing
file is overwritten and standard output stays empty. The exit code is
unchanged, and one `Wrote validation report to <PATH>` line goes to standard
error. A file that can't be created exits `1` with the reason on standard
error.

`--list-checks` takes no dataset. It reports, for each rule pack keyed to an
IHO check catalogue (S-58 Ed 8.0.0, S-158:101 Ed 1.1.0, and S-158:100
Ed 1.0.0 four times: the checks S-158:101 §5 applies to an S-101 dataset, the
Part 10b checks on GML datasets, the Part 10c checks on S-102, S-104 and S-111
files, and the Part 15 and 17 checks on an exchange set; `rulePack` tells them
apart; and S-158:98 Ed 1.0.0), how many of the catalogue's live checks the pack implements, by class. Use `--format json` to get a
`catalogues` array with `standard`, `edition`, `rulePack`, `implemented`,
`total`, per-class `classes`, and the `notImplemented` check ids. It exits
`0`; passing a dataset with it is a usage error.
