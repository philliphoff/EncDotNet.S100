#### Agent guidance

Pass an S-101 base dataset (`.000`), `--to s57` and an explicit output path.
Sibling update datasets are folded in first unless `--no-updates` is given. Use
`--report` to capture what S-65 Annex C dropped, folded into `INFORM` or
restructured, as JSON with the Annex C clause for each drop.

The output is an S-57 Edition 3.1 base cell for testing and for tools that read
only S-57 (GDAL/OGR, OpenCPN). It is not a production ENC: Annex C expects the
producer to finish the cell by hand. Don't present it as a chart for
navigation. The command runs the S-58 checks the library implements (the
Critical checks of §3.1, §3.2 and §3.4, check 2000 and the DSID/DSPM checks,
not all of S-58) and prints
them; check 2000 findings S-65 Annex C sanctions are counted as expected. The
`--report` JSON has them under `s58`. They don't change the exit code.

With `--exchange-set`, `-o` names a directory and the command writes
`ENC_ROOT/CATALOG.031` and `ENC_ROOT/<cell>/<cell>.000` inside it. Give an
8-character S-57 cell name with `--cell-name`; it defaults to the source file
name and warns when that isn't one. `s100 validate <dir>/ENC_ROOT/CATALOG.031`
checks the catalogue CRCs, and `s100 info` reads the cell back as `S-57`.

The Annex C choices have options: `--no-optional-inform`,
`--inform-separator`, `--max-inform-length` with `--inform-length keep|truncate`,
`--national-language <ISO 639-2>` and `--name-without-usage by-language|drop`.
Leave them at their defaults unless the user asks.

#### Update outcome

Discovering an update dataset doesn't mean it applied. An unreadable file, one
that isn't an update (DSID `PROF` not `2`), one for another edition (DSID
`DSED`), one after a gap in the update numbers, one that fails to apply, or
anything after a file that stopped the sequence isn't applied; the command
prints why and still exits `0`. Read the outcome from the report's `updates`
object, not from stdout:

- `base` and `appliedThrough`: `{ "edition", "update" }` of the base dataset
  and of the last update applied.
- `discovery`: `siblings`, or `off` with `--no-updates`.
- `discovered`, `applied`: how many files were found, and how many applied.
- `complete`: `true` when every discovered file applied.
- `files`: one entry per discovered file, in update order, with `file`,
  `update`, `edition`, `outcome`, `applied` and `reason`. `outcome` is one of
  `applied`, `unreadable`, `notAnUpdate`, `otherEdition`, `gap`, `failed` or
  `notReached`.
- `messages`: `{ "severity": "info" | "warning" | "error", "update", "text" }`.

In a pipeline that must not convert a stale cell, pass `--strict-updates`: it
exits `10` when `complete` would be `false`. The output and report are still
written, so read `updates.files` to see which file stopped the chain.
