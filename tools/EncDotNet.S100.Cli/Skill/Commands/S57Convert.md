#### Agent guidance

Pass an S-57 base cell (`.000`) and an explicit output path. By default,
sequential sibling updates are discovered and folded into the source state
before translation; use `--no-updates` only when the bare base edition is
required. Use `--report` to capture translation coverage and dropped or
unmapped content as JSON.

The product written depends on the cell. An inland ENC (its `DSID` declares
`PRSP` = 10, e.g. a USACE river chart) is written as an S-401 (IEHG inland ENC)
dataset; any other cell is written as S-101. The choice is made after sibling
updates are folded. Leave `--target` at `auto` unless a specific product is
required:

- `--target s101` on an inland cell writes S-101, which drops the inland object
  classes and attributes that have no S-101 equivalent.
- `--target s401` on a maritime cell writes S-401 and prints a warning; maritime
  content that S-401 does not define is dropped.

The summary line names the product and edition written (`as S-401 1.3.0`). The
`--report` JSON carries `product`, `productEdition` and `detectedProduct` (what
`auto` would have chosen). The output file name is taken as given; `s100 info`
on the result reports `S-401` or `S-101`.

S-57 doesn't record the language of national names and texts (`NOBJNM`,
`NINFOM`, `NTXTDS`). It's inferred from the producing agency where that settles
it, and is `und` otherwise; the report's `nationalLanguage` says which was used.
Pass `--national-language <ISO 639-2>` when you know it.

#### Update outcome

Discovering an update file doesn't mean it applied. An update for another
edition (DSID `EDTN`), one after a gap in `UPDN`, one whose records don't
follow on (`RVER`), or anything after a cancelling update (`EDTN` = 0) isn't
applied; the command prints why and still exits `0`. Read the outcome from the
report's `updates` object, not from stdout:

- `base` and `appliedThrough`: `{ "edition", "update" }` of the base cell and
  of the last update applied.
- `discovery`: `siblings`, or `off` with `--no-updates`.
- `discovered`, `applied`: how many files were found, and how many applied.
- `complete`: `true` when every discovered file is held and the cell isn't
  cancelled. `cancelled` and `cancelledByUpdate` report a cancellation.
- `files`: one entry per discovered file, in update order, with `file`,
  `update`, `edition`, `outcome`, `applied` and `reason`. `outcome` is one of
  `applied`, `alreadyIncluded` (a re-issue already holds it; `applied` is
  `true`), `cancelsCell`, `otherEdition`, `gap`, `recordsOutOfSequence`,
  `unnumbered`, `failed` or `notReached`.
- `messages`: `{ "severity": "info" | "warning" | "error", "update", "text" }`.

In a pipeline that must not convert a stale cell, pass `--strict-updates`: it
exits `10` when `complete` would be `false`. The output and report are still
written, so read `updates.files` to see which file stopped the chain.
