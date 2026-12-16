# Portrayal snapshots and performance baseline

The encoding-independent portrayal work moves every vector product onto shared
Lua and XSLT engine adapters, one phase at a time. Each phase has to show that
it changed no product's portrayal and didn't slow anything down. This note
records the two checks that phase 0 adds for that: drawing-instruction
snapshots, and a performance baseline with its measured run-to-run noise.

## Problem

The existing checks don't cover a portrayal refactor:

- Golden images in `tests/EncDotNet.S100.VisualRegression.Tests` miss changes
  that render the same at the tested view, such as a different viewing group,
  scale minimum, alert reference or instruction order, and they cover few
  products.
- `LuaEngineDifferentialTests` compares the two Lua engines with each other,
  not a change with the code before it, and it covers only Lua products.
- The CI performance gate compares a pull request with its base, but nobody
  had measured how much its scenarios move between two runs of the same code,
  so a delta couldn't be read against the noise.

## Drawing-instruction snapshots

`PortrayalSnapshotTests` in `tests/EncDotNet.S100.Pipelines.Tests` portrays
every committed fixture of every vector product through the real dataset
processor, the same path the viewer and the `s100` CLI use. It writes the
display list after rule execution and the pipeline's post-processing, before
scene building,
and compares it with a file under
`tests/EncDotNet.S100.Pipelines.Tests/Snapshots/Portrayal/<product>/`.

| Product | Fixtures | Catalogue editions |
|---|---|---|
| S-101 | Every cell under `tests/datasets/S101/` | Each bundled edition (2.0.0 and 2.1.0), pinned with `CatalogueEditions` |
| S-57 | `US5MA1BO.000`, drawn through its S-101 translation | Latest |
| S-401 | The S-57 fixture with its DSID set to inland ENC (`SyntheticS57Cell`), drawn through its S-401 translation | Bundled S-401 catalogue |
| S-122, S-124, S-125, S-127, S-128, S-129, S-131, S-201, S-411, S-412, S-421 | Every `.gml` file in the product's `tests/datasets/` folder | Bundled catalogue |

S-125 snapshots hold both passes: the XSLT status catalogue and the S-101 Lua
portrayal of the aids themselves.

Each snapshot starts with the fixture, the edition and the product, followed by
one block for each vector sub-layer (key, S-98 display plane, priority and
instruction count) and its instructions, one a line.
`DrawingInstructionTextWriter` in `EncDotNet.S100.Core` writes the lines. It
writes only the fields that differ from their defaults, so a new instruction
property doesn't change existing snapshots until a product sets it.
`DrawingInstructionTextWriterTests` fails when a property is added to an
instruction type without being written.

A fixture whose rules fail records the first line of the error instead of a
display list. No fixture does today. `S131/harbour_typed.gml` did until the
published S-131 Edition 2.0.0 catalogue arrived (#2092): its `MysteryFeature`, a
feature type the catalogue doesn't define, used to stop the whole S-131 Lua run
with `Invalid feature code`. The published rules draw it with the default
symbol instead.

Portrayal runs on Lua-CSharp, the default engine, whatever `S100_LUA_ENGINE`
says, with a default `RenderContext` (day palette and base display settings).

### Accept an intended change

Rerun the tests with the update variable set, then review the snapshot diff
with the code change:

```bash
S100_UPDATE_PORTRAYAL_SNAPSHOTS=1 dotnet test tests/EncDotNet.S100.Pipelines.Tests \
    -c Release --filter "FullyQualifiedName~PortrayalSnapshotTests"
git diff --stat tests/EncDotNet.S100.Pipelines.Tests/Snapshots
```

A new fixture gets a snapshot the same way. `Every_snapshot_file_has_a_case`
fails on a snapshot whose fixture was removed or renamed, so delete it with
the fixture.

## Performance baseline

The baseline was recorded with PerfRunner `baseline` (3 warmup and 20 measured
iterations) at commit `99a58ee9fbd6`, the commit before phase 0 changed any
code. It is in `tools/EncDotNet.S100.PerfRunner/baselines/99a58ee9fbd6/`, and
`baselines/CURRENT` names it. The machine was a 4-CPU x64 Linux container
running .NET 10.0.16, with the synthetic corpus only.

### Run-to-run noise

To measure noise, `tools/perf/interleave.sh` ran the same PerfRunner build on
both sides, with the CI gate's settings (5 rounds of 4 iterations a side after
3 warmup iterations), and PerfReport `gate` compared the sides. This was done
three times. Every difference is noise, because both sides ran the same code.
The three gate reports are in the baseline's `noise/` folder.

| Scenario | Δ median, runs 1 / 2 / 3 (%) | Largest \|Δ\| (%) | Base median, runs 1 / 2 / 3 (ms) |
|---|---|---|---|
| `area-encounters` | +2.0 / +10.6 / +8.3 | 10.6 | 217.04 / 200.30 / 177.51 |
| `exchange-set-open` | −3.0 / +8.4 / −18.0 | 18.0 | 0.53 / 0.70 / 0.96 |
| `s101-portray-cold` | −4.9 / +0.6 / +11.9 | 11.9 | 162.07 / 158.59 / 128.96 |
| `s101-portray-warm` | +2.0 / −13.8 / −5.1 | 13.8 | 0.54 / 0.58 / 0.60 |
| `s101-render-repeat` | −5.5 / −2.1 / −6.3 | 6.3 | 4.75 / 4.06 / 5.21 |
| `s101-render-warm` | −6.7 / +6.1 / +4.4 | 6.7 | 0.53 / 0.49 / 0.54 |
| `s102-coverage` | +1.5 / −3.5 / +3.0 | 3.5 | 1.37 / 1.35 / 1.35 |
| `s102-coverage-open` | +3.6 / −8.5 / +16.2 | 16.2 | 1.42 / 1.42 / 1.52 |
| `s102-coverage-render-large` | −1.1 / −26.5 / −2.0 | 26.5 | 150.05 / 156.11 / 116.82 |
| `s102-coverage-render-repeat` | +4.4 / −6.2 / +3.7 | 6.2 | 948.95 / 933.92 / 833.17 |
| `s102-coverage-viewport-fit` | +10.8 / −14.8 / +7.0 | 14.8 | 88.42 / 105.00 / 83.01 |
| `s102-coverage-viewport-zoomed-in` | +5.0 / −4.7 / −2.3 | 5.0 | 1.27 / 1.27 / 1.17 |
| `s102-coverage-viewport-zoomed-out` | −0.9 / −13.7 / −1.9 | 13.7 | 5.82 / 6.43 / 5.27 |
| `s111-arrow-repeat` | −20.5 / +6.0 / +2.8 | 20.5 | 20.45 / 15.09 / 13.52 |
| `s124-vector` | +22.0 / −1.8 / −11.2 | 22.0 | 0.51 / 0.53 / 0.62 |
| `s201-vector` | +4.7 / +35.4 / +14.8 | 35.4 | 0.33 / 0.37 / 0.34 |

The real-corpus scenarios (`s101-real-*`, `s101-pick-warm`, `s102-real-warm`,
`s111-real-warm`) are left out: without their licensed data they fail at once
and measure nothing.

All three runs passed the gate, and no scenario reached its retry zone. Two
results matter for the portrayal phases:

- `s101-portray-cold`, the one gated scenario that runs the S-101 Lua rules
  each iteration, moved by up to 11.9% between runs of the same code. That is
  above the gate's 10% threshold; the gate passed because its MAD test also
  has to fail. A phase's delta on this scenario under about 12% is within
  noise on this kind of machine.
- Scenarios with a base median under 100 ms aren't gated (`--min-abs 100`),
  and their deltas of 20–35% here are noise. This covers `s101-portray-warm`,
  which reopens a processor whose instructions are cached, and the S-124 and
  S-201 XSLT scenarios.

### Compare a phase with the baseline

Each phase runs the CI performance gate against its base, as every pull
request does. For a longer local comparison with the baseline, record a
baseline on the branch and diff the scenarios the phase affects:

```bash
dotnet run --project tools/EncDotNet.S100.PerfRunner -c Release -- baseline --out /tmp/perf
BASELINE_SHA=$(cat tools/EncDotNet.S100.PerfRunner/baselines/CURRENT)
dotnet run --project tools/EncDotNet.S100.PerfReport -c Release -- diff \
    tools/EncDotNet.S100.PerfRunner/baselines/$BASELINE_SHA/s101-portray-cold.jsonl \
    /tmp/perf/*/s101-portray-cold.jsonl
```

Read a delta against the noise table above. A phase that regresses cold load,
render or `viewer-stress` settle times by more than the measured noise doesn't
merge.

## Limitations

- No PerfRunner scenario portrays a GML product through Lua (S-131) or the
  S-125 Lua pass, and the S-124 and S-201 XSLT scenarios are too short to be
  gated. A slowdown on those paths shows up only in `viewer-stress` settle
  times or a local measurement.
- The noise was measured on one machine. CI runners are shared, and their
  noise can be larger.

## Alternatives considered

- **Hash each fixture's display list.** A hash is small, but a failure says
  only that something changed, not what. Text snapshots show the change in
  review.
- **Extend `DrawingInstructionSerializer`.** It is a binary cache format whose
  version changes with the instruction shape. A text form that leaves default
  fields out is stable across those changes and readable in a diff.
- **Render golden images for every fixture.** Images miss instruction changes
  that draw the same, cost more to run and need a tolerance.
