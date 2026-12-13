# Lazy chart cells for `s100 tiles serve` — Design Note

> Status: **Implemented** (issue #1933).

## Problem

`s100 tiles serve` opened every dataset, portrayed all of them and lowered
them into one composition (`TileRenderSession.Prepare` → `TileScene` →
`ChartCompositor.PrepareAsync`) before it started listening. Everything
stayed resident, so memory grew with the number of datasets. A 299-cell S-101
set was killed at 3.5 GiB before it served a tile. The tile caches
(`--cache-mb`, `--cache-dir`) bound rendered tiles only.

## Approach

Chart cells become **lazy**: datasets whose processor implements
`IVectorCellSummary` (S-57, S-101 and S-401 cells that don't vary with time).
Every other dataset (coverages, GML products, weather, AML) stays
**resident**: it is opened and portrayed as before. Those datasets are few,
and the S-98 rules read them across the whole area.

1. **Index at start-up, without portrayal.** `TileRenderSession.TryOpen` opens
   each dataset in turn. It reads a `TileDataset` entry for each and closes
   chart cells again straight away. The entry holds the path, the spec, the
   geographic extent (every coordinate of the cell) and the
   `VectorCellSummary`: the minimum, maximum and compilation display scales
   and the `DataCoverage` areas. The processors build their
   `VectorPortrayalResult`'s cell values from the same summary, so the two
   agree. The `/datasets` entry is captured here too.
2. **Layout from the index.** The zoom range uses the summaries' scales, as it
   used the portrayal results' scales before. The area is the union of the
   chart cells' extents and the resident datasets' composition
   (`ChartCompositeOptions.ExtentBoxes`). `ChartTileOptions.WorldCopies`
   carries the ±360° decision for the whole area, so every block makes the
   same one.
3. **Per-block composition.** For a block, or a WMS view, `TileScene` takes the
   cells that reach it: their extent comes within one tile of the box, on
   either side of the antimeridian. This is the rule `--manage-datasets`
   already keys tiles by. It skips a cell that is past its minimum display
   scale at the zoom. Such a cell draws nothing, and its finer-coverage clip is
   off (`FinerCoverage.IsActiveAt`). The exception is when a resident coverage
   dataset is served with S-101 cells, because the clip-to-water rules then
   read every cell's land. The cells and the resident datasets are composed in
   input order. The S-98 order and rules, finer-cell suppression (#859) and
   label declutter therefore run on the datasets that can draw there.
4. **Bounded cell cache.** `PreparedCellCache` keeps opened cells, their
   portrayal per style, and their lowered, indexed scenes. It is an LRU under
   `--dataset-memory-mb`. The default is a third of
   `GCMemoryInfo.TotalAvailableMemoryBytes`, which follows a container limit.
   A cell's weight is the live heap its load added: full blocking collections
   before and after, split across the batch by drawing instructions. The
   weight is never below the bytes per instruction averaged over earlier
   loads. A block's cells are leased while it renders and never closed during
   the lease. Compositions are kept with the cells they hold
   (`PreparedCellCache.Share`) and dropped as soon as one of those cells
   closes, so a composition never keeps a closed cell alive. Cells are
   portrayed one at a time. Portraying several at once ran the process out of
   memory under a container limit, and one at a time took no longer.
5. **Clear failure.** Suppose a block's cells weigh more than the whole
   budget, either known from an earlier load or measured after loading. The
   request then fails with `DatasetMemoryBudgetException`. Out-of-memory during
   a load is turned into the same exception after the idle cells are closed.
   `TileServer` answers 503 with the message, which names `--dataset-memory-mb`
   and `--metatile`, and logs the message without a stack trace.
6. **Readiness.** No chart cell is portrayed before the server listens, so
   `/healthz` and `--ready-json` arrive once indexing is done.

Two leaks found along the way are fixed where they live:

- `WorkScheduler`'s worker loop took jobs through an `out` local, so an idle
  worker kept its last job, and the closed cell its closure held, alive. The
  job now runs in its own method, and the slot is cleared.
- `VectorCompositeLayer` built a spatial index per layer. Every block
  composition of the same cell therefore built and kept its own copy. The
  index is now kept per `VectorScene`.

## What stays identical, and what changes

- Tiles: every sampled tile was byte-identical to the eager build (see
  Measurements), including finer-cell suppression and SCAMIN culling.
- The area is the union of the cells' data extents, not of their drawn ops. On
  the Washington set its west edge moves 0.06° west. The reference latitude,
  and so every zoom level's scale, is unchanged.
- Label declutter is greedy over a composition. A collision chain that runs
  from outside a block's reach into the block could resolve differently. No
  difference showed in the samples.
- `tiles export` keeps one composition of every cell per zoom level, unbounded
  (`cellBudget: long.MaxValue`), so its output doesn't change. It reopens
  the cells it indexed. Exporting large areas within a budget, block by block,
  is left for later.

## Measurements

The corpora are 278 NOAA Washington S-57 cells and 122 IC-ENC S-101 cells
(North Sea: NL, BE, DE, GB, DK). For each run, the server starts, then 25
tiles are fetched at zooms 8–16 around five places, then the server stops.
The peak RSS comes from `/usr/bin/time -l`. "Container" emulates the reported
3.5 GiB Azure container: `DOTNET_GCHeapHardLimit` is 2.625 GiB (the 75% that
.NET takes from a container limit) and `DOTNET_GCHeapCount=4` is set.

| Corpus | Run | Ready | Peak RSS | Tiles drawn |
|---|---|---|---|---|
| WA S-57 | before, no limit | 19.2 s | 11.4 GB | 20 |
| WA S-57 | after, no limit | 6.2 s | 5.3 GB | the same 20, byte-identical |
| WA S-57 | before, container | dies while portraying | — | none |
| WA S-57 | after, container (two runs) | 6.5–6.7 s | 2.7–2.8 GB | the same 20, byte-identical |
| S-101 | before, no limit | 13.1 s | 7.0 GB | 10 |
| S-101 | after, no limit | 3.5 s | 3.5 GB | the same 10, byte-identical |
| S-101 | before, container | dies while portraying | — | none |
| S-101 | after, container | 3.7 s | 1.8 GB | the same 10, byte-identical |

The other 5 of the 25 tiles requested are below the minimum zoom and answer
204 in every run. All "after" runs use the default `--dataset-memory-mb`.

Without a memory limit the GC lets the heap grow ahead of what is live, so
RSS stays above the budget. Under a limit it follows the budget. Portrayed
S-57 cells weigh about 50–130 MB each, which includes the source and
translated data, geometry and each cell's own Lua state. A 4×4 block at zoom
12 on the Washington set reaches 9–11 cells, so it needs about 1 GB. With
cells portrayed two at a time, the container runs hit out-of-memory errors at
the default budget. After the first one the process mostly kept failing, so
cells are now portrayed one at a time.

## Not covered

- Resident datasets (coverages, GML, weather) are portrayed and kept as
  before. Coverages are portrayed again per zoom over the whole area.
- WMS `GetFeatureInfo` opens its own feature catalogue on first use
  (`DatasetFeatureQuery`). It doesn't portray, but it holds every cell open.
- After an out-of-memory error, a process near its limit doesn't always
  recover fully. The budget is there to avoid one.
