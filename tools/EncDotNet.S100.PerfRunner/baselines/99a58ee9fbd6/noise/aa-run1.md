# Performance Gate

✅ **PASSED** — no regressions.

Threshold: **10.0%**, MAD multiplier (k): **3.0**, retry-zone mult: **2.0×**

## Scenario summary

| Scenario | Status | Δ median (%) | z (Δ/MAD) | Base median (ms) | Samples (b/c) |
|----------|--------|--------------|-----------|------------------|---------------|
| area-encounters | ✅ pass | +2.0 | +0.15 | 217.04 | 20/20 |
| exchange-set-open | ✅ pass | -3.0 | -0.11 | 0.53 | 20/20 |
| s101-pick-warm | ✅ pass | -2.8 | -0.10 | 0.09 | 5/5 |
| s101-portray-cold | ✅ pass | -4.9 | -0.25 | 162.07 | 20/20 |
| s101-portray-warm | ✅ pass | +2.0 | +0.10 | 0.54 | 20/20 |
| s101-real-cold | ✅ pass | +0.2 | +0.01 | 0.04 | 5/5 |
| s101-real-warm | ✅ pass | -30.2 | -1.29 | 0.06 | 5/5 |
| s101-render-repeat | ✅ pass | -5.5 | -0.12 | 4.75 | 20/20 |
| s101-render-warm | ✅ pass | -6.7 | -0.33 | 0.53 | 20/20 |
| s102-coverage | ✅ pass | +1.5 | +0.39 | 1.37 | 20/20 |
| s102-coverage-open | ✅ pass | +3.6 | +0.35 | 1.42 | 20/20 |
| s102-coverage-render-large | ✅ pass | -1.1 | -0.08 | 150.05 | 20/20 |
| s102-coverage-render-repeat | ✅ pass | +4.4 | +1.14 | 948.95 | 20/20 |
| s102-coverage-viewport-fit | ✅ pass | +10.8 | +1.48 | 88.42 | 20/20 |
| s102-coverage-viewport-zoomed-in | ✅ pass | +5.0 | +0.25 | 1.27 | 20/20 |
| s102-coverage-viewport-zoomed-out | ✅ pass | -0.9 | -0.06 | 5.82 | 20/20 |
| s102-real-warm | ✅ pass | +15.0 | +1.32 | 0.03 | 5/5 |
| s111-arrow-repeat | ✅ pass | -20.5 | -2.12 | 20.45 | 20/20 |
| s111-real-warm | ✅ pass | +16.3 | +3.80 | 0.04 | 5/5 |
| s124-vector | ✅ pass | +22.0 | +1.17 | 0.51 | 20/20 |
| s201-vector | ✅ pass | +4.7 | +0.15 | 0.33 | 20/20 |

## area-encounters

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 217.04 | 221.29 |
| Baseline MAD (ms) | 27.90 | — |
| Δ median | — | +2.0% |
| z (Δ/MAD) | — | +0.15 |

## exchange-set-open

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 0.53 | 0.51 |
| Baseline MAD (ms) | 0.14 | — |
| Δ median | — | -3.0% |
| z (Δ/MAD) | — | -0.11 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.asset.read | 83.29 | 113.50 | +36.3% | ❌ |
| s100.exchangeset.parse | 79.38 | 92.79 | +16.9% | ❌ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.asset.read.duration | 0.69 | 0.31 | -54.8% | ✅ |

## s101-pick-warm

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 5 | 5 |
| Median (ms) | 0.09 | 0.09 |
| Baseline MAD (ms) | 0.03 | — |
| Δ median | — | -2.8% |
| z (Δ/MAD) | — | -0.10 |

## s101-portray-cold

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 162.07 | 154.06 |
| Baseline MAD (ms) | 31.75 | — |
| Δ median | — | -4.9% |
| z (Δ/MAD) | — | -0.25 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.cell.pattern_clip | 283.57 | 295.42 | +4.2% | ▫️ |
| s100.cell.portray | 3988.83 | 4037.95 | +1.2% | ▫️ |
| s100.cell.scene_build | 5260.96 | 5132.75 | -2.4% | ▫️ |
| s100.featurecatalogue.parse | 291.73 | 357.43 | +22.5% | ❌ |
| s100.lua.execute | 2960.48 | 2985.04 | +0.8% | ▫️ |
| s100.lua.rule.invoke | 1314.01 | 1382.63 | +5.2% | ❌ |
| s100.pipeline.vector.execute_rules | 3027.09 | 3053.94 | +0.9% | ▫️ |
| s100.pipeline.vector.stage.lua | 2969.82 | 3001.53 | +1.1% | ▫️ |
| s100.pipeline.vector.stage.rule_select | 24.89 | 24.15 | -3.0% | ▫️ |
| s100.pipeline.vector.stage.sort | 15.70 | 10.25 | -34.7% | ✅ |
| s100.pipeline.vector.stage.viewing_groups | 8.13 | 6.65 | -18.3% | ✅ |
| s100.render.frame | 5045.99 | 4904.27 | -2.8% | ▫️ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.hit.count | 6.00 | 6.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.lua.execute.duration | 719.33 | 559.94 | -22.2% | ✅ |
| s100.lua.feature.instructions.count | 14.00 | 14.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 28.00 | 28.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 14.00 | 14.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 21.00 | 21.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 14.00 | 14.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 14.00 | 14.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 14.00 | 14.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 14.00 | 14.00 | +0.0% | ▫️ |
| s100.lua.features.count | 161.00 | 161.00 | +0.0% | ▫️ |
| s100.lua.instructions.emitted.count | 273.00 | 273.00 | +0.0% | ▫️ |
| s100.lua.rule.invoke.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.lua.rule.invoke.count | 84.00 | 84.00 | +0.0% | ▫️ |
| s100.lua.rule.invoke.duration | 311.80 | 241.51 | -22.5% | ✅ |
| s100.lua.rule.invoke.duration | 12.01 | 6.90 | -42.5% | ✅ |
| s100.lua.source.cache.hit.count | 1302.00 | 1302.00 | +0.0% | ▫️ |
| s100.lua.source.cache.miss.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.pattern.cache.miss.count | 14.00 | 14.00 | +0.0% | ▫️ |
| s100.pipeline.features.in | 84.00 | 84.00 | +0.0% | ▫️ |
| s100.pipeline.stage.duration | 722.34 | 561.85 | -22.2% | ✅ |
| s100.pipeline.stage.duration | 4.83 | 4.88 | +1.1% | ▫️ |
| s100.pipeline.stage.duration | 2.70 | 1.84 | -31.8% | ✅ |
| s100.pipeline.stage.duration | 1.72 | 1.17 | -32.3% | ✅ |
| s100.pipeline.stage.instructions.count | 273.00 | 273.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 273.00 | 273.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 273.00 | 273.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 12.00 | 12.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 1302.00 | 1302.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 78.00 | 78.00 | +0.0% | ▫️ |
| s100.portrayal.cache.miss.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.portrayal.cache.miss.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.portrayal.cache.miss.count | 13.00 | 13.00 | +0.0% | ▫️ |
| s100.render.frame.duration | 1147.56 | 831.11 | -27.6% | ✅ |
| s100.render.instructions.processed.count | 273.00 | 273.00 | +0.0% | ▫️ |
| s100.symbol.cache.hit.count | 49.00 | 49.00 | +0.0% | ▫️ |
| s100.symbol.cache.miss.count | 77.00 | 77.00 | +0.0% | ▫️ |
| s100.symbol.resolve.duration | 0.18 | 0.10 | -46.4% | ✅ |
| s100.symbol.resolve.duration | 40.46 | 14.03 | -65.3% | ✅ |

## s101-portray-warm

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 0.54 | 0.55 |
| Baseline MAD (ms) | 0.12 | — |
| Δ median | — | +2.0% |
| z (Δ/MAD) | — | +0.10 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.cell.pattern_clip | 0.11 | 0.10 | -12.2% | ✅ |
| s100.cell.portray | 290.49 | 283.94 | -2.3% | ▫️ |
| s100.cell.scene_build | 593.81 | 464.99 | -21.7% | ✅ |
| s100.lua.execute | 271.82 | 266.23 | -2.1% | ▫️ |
| s100.lua.rule.invoke | 111.39 | 112.90 | +1.4% | ▫️ |
| s100.pipeline.vector.execute_rules | 273.58 | 271.81 | -0.6% | ▫️ |
| s100.pipeline.vector.stage.lua | 272.15 | 266.48 | -2.1% | ▫️ |
| s100.pipeline.vector.stage.rule_select | 0.54 | 0.57 | +5.5% | ❌ |
| s100.pipeline.vector.stage.sort | 0.23 | 4.12 | +1708.9% | ❌ |
| s100.pipeline.vector.stage.viewing_groups | 1.21 | 1.05 | -12.7% | ✅ |
| s100.render.frame | 563.76 | 448.58 | -20.4% | ✅ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.lua.execute.duration | 95.37 | 33.95 | -64.4% | ✅ |
| s100.lua.feature.instructions.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 4.00 | 4.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 3.00 | 3.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.lua.features.count | 23.00 | 23.00 | +0.0% | ▫️ |
| s100.lua.instructions.emitted.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.lua.rule.invoke.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.lua.rule.invoke.count | 12.00 | 12.00 | +0.0% | ▫️ |
| s100.lua.rule.invoke.duration | 39.16 | 16.43 | -58.1% | ✅ |
| s100.lua.rule.invoke.duration | 0.36 | 0.33 | -8.0% | ▫️ |
| s100.lua.source.cache.hit.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.pattern.cache.miss.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.pipeline.features.in | 12.00 | 12.00 | +0.0% | ▫️ |
| s100.pipeline.stage.duration | 95.47 | 33.98 | -64.4% | ✅ |
| s100.pipeline.stage.duration | 0.09 | 0.11 | +13.5% | ❌ |
| s100.pipeline.stage.duration | 0.03 | 0.02 | -26.8% | ✅ |
| s100.pipeline.stage.duration | 0.19 | 0.14 | -26.3% | ✅ |
| s100.pipeline.stage.instructions.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 273.00 | 273.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 14.00 | 14.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 91.00 | 91.00 | +0.0% | ▫️ |
| s100.render.frame.duration | 149.36 | 65.05 | -56.4% | ✅ |
| s100.render.instructions.processed.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.symbol.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.symbol.cache.miss.count | 11.00 | 11.00 | +0.0% | ▫️ |
| s100.symbol.resolve.duration | 0.01 | 0.01 | -5.3% | ▫️ |
| s100.symbol.resolve.duration | 1.35 | 1.35 | +0.3% | ▫️ |

## s101-real-cold

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 5 | 5 |
| Median (ms) | 0.04 | 0.04 |
| Baseline MAD (ms) | 0.01 | — |
| Δ median | — | +0.2% |
| z (Δ/MAD) | — | +0.01 |

## s101-real-warm

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 5 | 5 |
| Median (ms) | 0.06 | 0.04 |
| Baseline MAD (ms) | 0.01 | — |
| Δ median | — | -30.2% |
| z (Δ/MAD) | — | -1.29 |

## s101-render-repeat

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 4.75 | 4.49 |
| Baseline MAD (ms) | 2.21 | — |
| Δ median | — | -5.5% |
| z (Δ/MAD) | — | -0.12 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.cell.pattern_clip | 0.13 | 0.13 | +3.4% | ▫️ |
| s100.cell.portray | 316.68 | 356.19 | +12.5% | ❌ |
| s100.cell.scene_build | 665.50 | 612.00 | -8.0% | ▫️ |
| s100.lua.execute | 256.64 | 267.74 | +4.3% | ▫️ |
| s100.lua.rule.invoke | 97.38 | 118.20 | +21.4% | ❌ |
| s100.pipeline.vector.execute_rules | 258.23 | 269.72 | +4.5% | ▫️ |
| s100.pipeline.vector.stage.lua | 256.90 | 268.14 | +4.4% | ▫️ |
| s100.pipeline.vector.stage.rule_select | 0.49 | 0.60 | +23.3% | ❌ |
| s100.pipeline.vector.stage.sort | 0.18 | 0.18 | +4.5% | ▫️ |
| s100.pipeline.vector.stage.viewing_groups | 8.14 | 6.34 | -22.1% | ✅ |
| s100.render.frame | 477.81 | 488.98 | +2.3% | ▫️ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.hit.count | 70.00 | 70.00 | +0.0% | ▫️ |
| s100.lua.execute.duration | 40.66 | 48.92 | +20.3% | ❌ |
| s100.lua.feature.instructions.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 4.00 | 4.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 3.00 | 3.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.lua.features.count | 23.00 | 23.00 | +0.0% | ▫️ |
| s100.lua.instructions.emitted.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.lua.rule.invoke.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.lua.rule.invoke.count | 12.00 | 12.00 | +0.0% | ▫️ |
| s100.lua.rule.invoke.duration | 15.97 | 20.97 | +31.3% | ❌ |
| s100.lua.rule.invoke.duration | 0.45 | 0.70 | +56.3% | ❌ |
| s100.lua.source.cache.hit.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.pattern.cache.hit.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.pattern.cache.miss.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.pipeline.features.in | 12.00 | 12.00 | +0.0% | ▫️ |
| s100.pipeline.stage.duration | 40.70 | 48.97 | +20.3% | ❌ |
| s100.pipeline.stage.duration | 0.09 | 0.14 | +62.8% | ❌ |
| s100.pipeline.stage.duration | 0.03 | 0.03 | -8.1% | ▫️ |
| s100.pipeline.stage.duration | 0.61 | 1.21 | +98.5% | ❌ |
| s100.pipeline.stage.instructions.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 2730.00 | 2730.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 140.00 | 140.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 70.00 | 70.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 910.00 | 910.00 | +0.0% | ▫️ |
| s100.render.frame.duration | 84.22 | 97.48 | +15.7% | ❌ |
| s100.render.instructions.processed.count | 78.00 | 78.00 | +0.0% | ▫️ |
| s100.symbol.cache.hit.count | 25.00 | 25.00 | +0.0% | ▫️ |
| s100.symbol.cache.miss.count | 11.00 | 11.00 | +0.0% | ▫️ |
| s100.symbol.resolve.duration | 0.02 | 0.04 | +47.1% | ❌ |
| s100.symbol.resolve.duration | 1.28 | 1.60 | +24.8% | ❌ |

## s101-render-warm

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 0.53 | 0.49 |
| Baseline MAD (ms) | 0.11 | — |
| Δ median | — | -6.7% |
| z (Δ/MAD) | — | -0.33 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.cell.pattern_clip | 0.10 | 0.15 | +45.8% | ❌ |
| s100.cell.portray | 515.95 | 435.78 | -15.5% | ✅ |
| s100.cell.scene_build | 583.10 | 474.53 | -18.6% | ✅ |
| s100.lua.execute | 481.82 | 425.06 | -11.8% | ✅ |
| s100.lua.rule.invoke | 232.22 | 221.61 | -4.6% | ▫️ |
| s100.pipeline.vector.execute_rules | 505.84 | 426.44 | -15.7% | ✅ |
| s100.pipeline.vector.stage.lua | 482.09 | 425.27 | -11.8% | ✅ |
| s100.pipeline.vector.stage.rule_select | 10.71 | 0.43 | -96.0% | ✅ |
| s100.pipeline.vector.stage.sort | 0.20 | 0.18 | -8.7% | ▫️ |
| s100.pipeline.vector.stage.viewing_groups | 0.95 | 0.73 | -23.6% | ✅ |
| s100.render.frame | 570.52 | 462.27 | -19.0% | ✅ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.lua.execute.duration | 73.38 | 79.16 | +7.9% | ❌ |
| s100.lua.feature.instructions.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 4.00 | 4.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 3.00 | 3.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.lua.feature.instructions.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.lua.features.count | 23.00 | 23.00 | +0.0% | ▫️ |
| s100.lua.instructions.emitted.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.lua.rule.invoke.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.lua.rule.invoke.count | 12.00 | 12.00 | +0.0% | ▫️ |
| s100.lua.rule.invoke.duration | 32.04 | 45.67 | +42.6% | ❌ |
| s100.lua.rule.invoke.duration | 0.36 | 0.41 | +14.4% | ❌ |
| s100.lua.source.cache.hit.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.pattern.cache.miss.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.pipeline.features.in | 12.00 | 12.00 | +0.0% | ▫️ |
| s100.pipeline.stage.duration | 73.43 | 79.19 | +7.8% | ❌ |
| s100.pipeline.stage.duration | 2.21 | 0.12 | -94.5% | ✅ |
| s100.pipeline.stage.duration | 0.02 | 0.04 | +77.9% | ❌ |
| s100.pipeline.stage.duration | 0.10 | 0.12 | +21.1% | ❌ |
| s100.pipeline.stage.instructions.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 273.00 | 273.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 14.00 | 14.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 91.00 | 91.00 | +0.0% | ▫️ |
| s100.render.frame.duration | 93.91 | 107.63 | +14.6% | ❌ |
| s100.render.instructions.processed.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.symbol.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.symbol.cache.miss.count | 11.00 | 11.00 | +0.0% | ▫️ |
| s100.symbol.resolve.duration | 0.01 | 0.01 | +19.1% | ❌ |
| s100.symbol.resolve.duration | 1.86 | 1.73 | -6.9% | ▫️ |

## s102-coverage

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 1.37 | 1.39 |
| Baseline MAD (ms) | 0.05 | — |
| Δ median | — | +1.5% |
| z (Δ/MAD) | — | +0.39 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.coverage.pyramid.build | 5.81 | 7.20 | +23.7% | ❌ |
| s100.dataset.open | 421.17 | 394.48 | -6.3% | ▫️ |
| s100.hdf5.dataset.read | 202.98 | 207.31 | +2.1% | ▫️ |
| s100.hdf5.file.open | 124.92 | 88.83 | -28.9% | ✅ |
| s100.hdf5.open | 37.63 | 35.27 | -6.3% | ▫️ |
| s100.pipeline.coverage.process | 54.39 | 56.25 | +3.4% | ▫️ |
| s100.pipeline.coverage.stage.read | 13.78 | 9.84 | -28.6% | ✅ |
| s100.pipeline.coverage.stage.resolve | 35.10 | 39.51 | +12.6% | ❌ |
| s100.render.coverage.build | 48.16 | 45.10 | -6.3% | ▫️ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 4557.00 | 4557.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 0.00 | 0.00 | N/A | ▫️ |
| s100.coverage.pyramid.build.duration | 0.91 | 0.73 | -19.7% | ✅ |
| s100.hdf5.read.bytes | 5208.00 | 5208.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 51.76 | 39.17 | -24.3% | ✅ |
| s100.hdf5.read.duration | 34.84 | 36.89 | +5.9% | ❌ |
| s100.hdf5.read.duration | 8.12 | 6.85 | -15.6% | ✅ |
| s100.pipeline.duration | 10.42 | 7.68 | -26.3% | ✅ |
| s100.pipeline.stage.duration | 1.47 | 1.20 | -17.8% | ✅ |
| s100.pipeline.stage.duration | 7.25 | 5.45 | -24.8% | ✅ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |

## s102-coverage-open

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 1.42 | 1.47 |
| Baseline MAD (ms) | 0.14 | — |
| Δ median | — | +3.6% |
| z (Δ/MAD) | — | +0.35 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.dataset.open | 100.34 | 78.95 | -21.3% | ✅ |
| s100.hdf5.dataset.read | 10.33 | 21.80 | +111.0% | ❌ |
| s100.hdf5.file.open | 14.58 | 24.88 | +70.6% | ❌ |
| s100.hdf5.open | 2.94 | 2.97 | +1.2% | ▫️ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.hdf5.read.bytes | 36456.00 | 36456.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 20.95 | 4.06 | -80.6% | ✅ |
| s100.hdf5.read.duration | 2.28 | 1.70 | -25.1% | ✅ |
| s100.hdf5.read.duration | 0.52 | 0.51 | -1.6% | ▫️ |

## s102-coverage-render-large

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 150.05 | 148.45 |
| Baseline MAD (ms) | 20.34 | — |
| Δ median | — | -1.1% |
| z (Δ/MAD) | — | -0.08 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.coverage.pyramid.build | 210.19 | 248.17 | +18.1% | ❌ |
| s100.dataset.open | 216.59 | 205.41 | -5.2% | ▫️ |
| s100.hdf5.dataset.read | 45.69 | 49.28 | +7.8% | ❌ |
| s100.hdf5.file.open | 25.40 | 21.12 | -16.8% | ✅ |
| s100.hdf5.open | 5.48 | 5.62 | +2.4% | ▫️ |
| s100.pipeline.coverage.process | 493.78 | 599.68 | +21.4% | ❌ |
| s100.pipeline.coverage.stage.read | 448.06 | 538.39 | +20.2% | ❌ |
| s100.pipeline.coverage.stage.resolve | 38.88 | 52.09 | +34.0% | ❌ |
| s100.render.coverage.build | 4823.21 | 5078.06 | +5.3% | ❌ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 7000000.00 | 7000000.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 0.00 | 0.00 | N/A | ▫️ |
| s100.coverage.pyramid.build.duration | 43.22 | 39.71 | -8.1% | ▫️ |
| s100.hdf5.read.bytes | 8000000.00 | 8000000.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 0.23 | 0.25 | +10.6% | ❌ |
| s100.hdf5.read.duration | 4.30 | 6.56 | +52.5% | ❌ |
| s100.hdf5.read.duration | 1.12 | 0.97 | -13.4% | ✅ |
| s100.pipeline.duration | 112.76 | 123.20 | +9.3% | ❌ |
| s100.pipeline.stage.duration | 100.45 | 110.61 | +10.1% | ❌ |
| s100.pipeline.stage.duration | 10.63 | 10.92 | +2.7% | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |

## s102-coverage-render-repeat

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 948.95 | 990.85 |
| Baseline MAD (ms) | 36.84 | — |
| Δ median | — | +4.4% |
| z (Δ/MAD) | — | +1.14 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.coverage.pyramid.build | 285.92 | 227.32 | -20.5% | ✅ |
| s100.dataset.open | 97.70 | 56.66 | -42.0% | ✅ |
| s100.hdf5.dataset.read | 39.84 | 15.98 | -59.9% | ✅ |
| s100.hdf5.file.open | 1.41 | 1.34 | -5.0% | ▫️ |
| s100.hdf5.open | 6.66 | 2.19 | -67.1% | ✅ |
| s100.pipeline.coverage.process | 4320.21 | 4364.67 | +1.0% | ▫️ |
| s100.pipeline.coverage.stage.read | 4028.98 | 4037.80 | +0.2% | ▫️ |
| s100.pipeline.coverage.stage.resolve | 222.98 | 254.41 | +14.1% | ❌ |
| s100.render.coverage.build | 35075.32 | 37021.64 | +5.5% | ❌ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 70000000.00 | 70000000.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 0.00 | 0.00 | N/A | ▫️ |
| s100.coverage.pyramid.build.duration | 51.33 | 49.07 | -4.4% | ▫️ |
| s100.hdf5.read.bytes | 8000000.00 | 8000000.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 0.28 | 0.31 | +10.0% | ❌ |
| s100.hdf5.read.duration | 2.76 | 2.56 | -7.3% | ▫️ |
| s100.hdf5.read.duration | 0.37 | 0.38 | +2.3% | ▫️ |
| s100.pipeline.duration | 848.25 | 753.55 | -11.2% | ✅ |
| s100.pipeline.stage.duration | 799.47 | 694.01 | -13.2% | ✅ |
| s100.pipeline.stage.duration | 35.05 | 35.53 | +1.4% | ▫️ |
| s100.portrayal.cache.hit.count | 70.00 | 70.00 | +0.0% | ▫️ |

## s102-coverage-viewport-fit

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 88.42 | 97.96 |
| Baseline MAD (ms) | 6.47 | — |
| Δ median | — | +10.8% |
| z (Δ/MAD) | — | +1.48 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.coverage.pyramid.build | 212.74 | 257.28 | +20.9% | ❌ |
| s100.dataset.open | 83.19 | 58.28 | -29.9% | ✅ |
| s100.hdf5.dataset.read | 27.94 | 30.59 | +9.5% | ❌ |
| s100.hdf5.file.open | 1.43 | 1.34 | -6.3% | ▫️ |
| s100.hdf5.open | 2.37 | 2.09 | -11.9% | ✅ |
| s100.pipeline.coverage.process | 368.77 | 411.60 | +11.6% | ❌ |
| s100.pipeline.coverage.stage.read | 356.09 | 396.07 | +11.2% | ❌ |
| s100.pipeline.coverage.stage.resolve | 9.79 | 12.37 | +26.4% | ❌ |
| s100.render.coverage.build | 2930.41 | 3215.92 | +9.7% | ❌ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 7000000.00 | 7000000.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 0.00 | 0.00 | N/A | ▫️ |
| s100.coverage.pyramid.build.duration | 36.59 | 56.53 | +54.5% | ❌ |
| s100.hdf5.read.bytes | 8000000.00 | 8000000.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 0.21 | 0.25 | +19.4% | ❌ |
| s100.hdf5.read.duration | 5.91 | 5.24 | -11.4% | ✅ |
| s100.hdf5.read.duration | 0.44 | 0.37 | -16.3% | ✅ |
| s100.pipeline.duration | 70.45 | 84.25 | +19.6% | ❌ |
| s100.pipeline.stage.duration | 67.90 | 81.04 | +19.4% | ❌ |
| s100.pipeline.stage.duration | 1.93 | 2.37 | +22.9% | ❌ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |

## s102-coverage-viewport-zoomed-in

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 1.27 | 1.34 |
| Baseline MAD (ms) | 0.25 | — |
| Δ median | — | +5.0% |
| z (Δ/MAD) | — | +0.25 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.coverage.pyramid.build | 37.20 | 55.50 | +49.2% | ❌ |
| s100.dataset.open | 82.43 | 71.43 | -13.3% | ✅ |
| s100.hdf5.dataset.read | 34.16 | 26.77 | -21.6% | ✅ |
| s100.hdf5.file.open | 0.78 | 1.08 | +38.3% | ❌ |
| s100.hdf5.open | 1.76 | 1.66 | -5.4% | ▫️ |
| s100.pipeline.coverage.process | 26.65 | 23.96 | -10.1% | ✅ |
| s100.pipeline.coverage.stage.read | 6.75 | 10.87 | +61.1% | ❌ |
| s100.pipeline.coverage.stage.resolve | 18.92 | 11.43 | -39.6% | ✅ |
| s100.render.coverage.build | 41.56 | 39.11 | -5.9% | ▫️ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 70000.00 | 70000.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 0.00 | 0.00 | N/A | ▫️ |
| s100.coverage.pyramid.build.duration | 9.69 | 5.74 | -40.8% | ✅ |
| s100.hdf5.read.bytes | 8000000.00 | 8000000.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 0.20 | 0.20 | +2.5% | ▫️ |
| s100.hdf5.read.duration | 2.61 | 2.75 | +5.2% | ❌ |
| s100.hdf5.read.duration | 0.34 | 0.31 | -8.8% | ▫️ |
| s100.pipeline.duration | 2.56 | 2.69 | +5.0% | ▫️ |
| s100.pipeline.stage.duration | 0.80 | 0.76 | -4.1% | ▫️ |
| s100.pipeline.stage.duration | 1.47 | 1.50 | +2.5% | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |

## s102-coverage-viewport-zoomed-out

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 5.82 | 5.77 |
| Baseline MAD (ms) | 0.83 | — |
| Δ median | — | -0.9% |
| z (Δ/MAD) | — | -0.06 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.coverage.pyramid.build | 53.90 | 42.10 | -21.9% | ✅ |
| s100.dataset.open | 95.46 | 118.63 | +24.3% | ❌ |
| s100.hdf5.dataset.read | 23.04 | 31.62 | +37.2% | ❌ |
| s100.hdf5.file.open | 0.85 | 0.91 | +6.5% | ❌ |
| s100.hdf5.open | 1.43 | 1.56 | +8.6% | ❌ |
| s100.pipeline.coverage.process | 68.64 | 82.39 | +20.0% | ❌ |
| s100.pipeline.coverage.stage.read | 58.23 | 64.04 | +10.0% | ❌ |
| s100.pipeline.coverage.stage.resolve | 7.99 | 15.91 | +99.0% | ❌ |
| s100.render.coverage.build | 209.89 | 218.66 | +4.2% | ▫️ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 437500.00 | 437500.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 14.00 | 14.00 | +0.0% | ▫️ |
| s100.coverage.pyramid.build.duration | 20.71 | 8.87 | -57.2% | ✅ |
| s100.hdf5.read.bytes | 8000000.00 | 8000000.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 0.36 | 0.23 | -37.4% | ✅ |
| s100.hdf5.read.duration | 2.39 | 2.41 | +0.7% | ▫️ |
| s100.hdf5.read.duration | 0.32 | 0.35 | +10.9% | ❌ |
| s100.pipeline.duration | 14.18 | 19.83 | +39.9% | ❌ |
| s100.pipeline.stage.duration | 11.83 | 13.38 | +13.1% | ❌ |
| s100.pipeline.stage.duration | 1.68 | 5.47 | +226.1% | ❌ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |

## s102-real-warm

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 5 | 5 |
| Median (ms) | 0.03 | 0.04 |
| Baseline MAD (ms) | 0.00 | — |
| Δ median | — | +15.0% |
| z (Δ/MAD) | — | +1.32 |

## s111-arrow-repeat

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 20.45 | 16.26 |
| Baseline MAD (ms) | 1.98 | — |
| Δ median | — | -20.5% |
| z (Δ/MAD) | — | -2.12 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.dataset.open | 116.72 | 124.83 | +6.9% | ❌ |
| s100.hdf5.dataset.read | 48.14 | 55.02 | +14.3% | ❌ |
| s100.hdf5.file.open | 3.54 | 3.06 | -13.7% | ✅ |
| s100.hdf5.open | 1.83 | 2.76 | +50.8% | ❌ |
| s100.pipeline.coverage.process | 153.75 | 119.29 | -22.4% | ✅ |
| s100.pipeline.coverage.stage.read | 128.92 | 100.56 | -22.0% | ✅ |
| s100.pipeline.coverage.stage.resolve | 6.66 | 6.29 | -5.5% | ▫️ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 196630.00 | 196630.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 0.00 | 0.00 | N/A | ▫️ |
| s100.hdf5.read.bytes | 22472.00 | 22472.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 8.88 | 6.00 | -32.4% | ✅ |
| s100.hdf5.read.duration | 10.83 | 10.70 | -1.2% | ▫️ |
| s100.hdf5.read.duration | 0.30 | 0.25 | -15.7% | ✅ |
| s100.pipeline.duration | 26.41 | 20.56 | -22.2% | ✅ |
| s100.pipeline.stage.duration | 20.88 | 16.77 | -19.7% | ✅ |
| s100.pipeline.stage.duration | 0.99 | 0.83 | -15.6% | ✅ |
| s100.portrayal.cache.hit.count | 70.00 | 70.00 | +0.0% | ▫️ |

## s111-real-warm

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 5 | 5 |
| Median (ms) | 0.04 | 0.04 |
| Baseline MAD (ms) | 0.00 | — |
| Δ median | — | +16.3% |
| z (Δ/MAD) | — | +3.80 |

## s124-vector

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 0.51 | 0.62 |
| Baseline MAD (ms) | 0.10 | — |
| Δ median | — | +22.0% |
| z (Δ/MAD) | — | +1.17 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.cell.portray | 534.47 | 586.98 | +9.8% | ❌ |
| s100.cell.scene_build | 9.87 | 13.38 | +35.6% | ❌ |
| s100.dataset.open | 75.91 | 56.02 | -26.2% | ✅ |
| s100.featurecatalogue.parse | 55.97 | 39.36 | -29.7% | ✅ |
| s100.pipeline.vector.process | 389.65 | 408.11 | +4.7% | ▫️ |
| s100.pipeline.vector.stage.assemble | 9.02 | 10.87 | +20.6% | ❌ |
| s100.pipeline.vector.stage.feature_xml | 26.89 | 19.95 | -25.8% | ✅ |
| s100.pipeline.vector.stage.rule_select | 6.22 | 6.02 | -3.4% | ▫️ |
| s100.pipeline.vector.stage.sort | 0.32 | 0.31 | -1.1% | ▫️ |
| s100.pipeline.vector.stage.viewing_groups | 0.48 | 0.85 | +79.5% | ❌ |
| s100.pipeline.vector.stage.xslt | 344.10 | 367.80 | +6.9% | ❌ |
| s100.render.frame | 2.01 | 3.76 | +86.8% | ❌ |
| s100.xslt.compile | 232.12 | 243.80 | +5.0% | ❌ |
| s100.xslt.transform | 78.85 | 93.76 | +18.9% | ❌ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.pipeline.drawinginstructions.out | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.pipeline.duration | 83.12 | 74.56 | -10.3% | ✅ |
| s100.pipeline.features.in | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.pipeline.stage.duration | 1.59 | 1.88 | +18.4% | ❌ |
| s100.pipeline.stage.duration | 6.65 | 3.09 | -53.5% | ✅ |
| s100.pipeline.stage.duration | 0.92 | 1.26 | +36.8% | ❌ |
| s100.pipeline.stage.duration | 0.04 | 0.04 | +17.4% | ❌ |
| s100.pipeline.stage.duration | 0.08 | 0.29 | +252.0% | ❌ |
| s100.pipeline.stage.duration | 73.37 | 67.35 | -8.2% | ▫️ |
| s100.pipeline.stage.instructions.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 6.00 | 6.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 6.00 | 6.00 | +0.0% | ▫️ |
| s100.portrayal.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.portrayal.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.render.frame.duration | 0.29 | 0.44 | +55.0% | ❌ |
| s100.render.instructions.processed.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.symbol.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.symbol.resolve.duration | 0.21 | 0.30 | +42.3% | ❌ |
| s100.xslt.transform.duration | 13.35 | 15.99 | +19.8% | ❌ |

## s201-vector

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 0.33 | 0.35 |
| Baseline MAD (ms) | 0.11 | — |
| Δ median | — | +4.7% |
| z (Δ/MAD) | — | +0.15 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.cell.portray | 875.58 | 906.81 | +3.6% | ▫️ |
| s100.cell.scene_build | 4.69 | 5.03 | +7.2% | ❌ |
| s100.dataset.open | 26.56 | 40.84 | +53.8% | ❌ |
| s100.featurecatalogue.parse | 131.26 | 144.84 | +10.3% | ❌ |
| s100.pipeline.vector.process | 843.44 | 864.66 | +2.5% | ▫️ |
| s100.pipeline.vector.stage.assemble | 0.17 | 0.30 | +83.1% | ❌ |
| s100.pipeline.vector.stage.feature_xml | 110.27 | 129.92 | +17.8% | ❌ |
| s100.pipeline.vector.stage.rule_select | 6.27 | 1.54 | -75.5% | ✅ |
| s100.pipeline.vector.stage.sort | 0.21 | 0.36 | +69.8% | ❌ |
| s100.pipeline.vector.stage.viewing_groups | 0.20 | 0.21 | +5.2% | ❌ |
| s100.pipeline.vector.stage.xslt | 724.63 | 730.70 | +0.8% | ▫️ |
| s100.render.frame | 0.49 | 0.54 | +9.8% | ❌ |
| s100.xslt.compile | 573.15 | 568.74 | -0.8% | ▫️ |
| s100.xslt.transform | 148.70 | 158.98 | +6.9% | ❌ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.pipeline.drawinginstructions.out | 0.00 | 0.00 | N/A | ▫️ |
| s100.pipeline.duration | 141.63 | 181.81 | +28.4% | ❌ |
| s100.pipeline.features.in | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.pipeline.stage.duration | 0.01 | 0.01 | +134.3% | ❌ |
| s100.pipeline.stage.duration | 16.46 | 21.39 | +29.9% | ❌ |
| s100.pipeline.stage.duration | 0.21 | 0.32 | +50.7% | ❌ |
| s100.pipeline.stage.duration | 0.02 | 0.16 | +598.2% | ❌ |
| s100.pipeline.stage.duration | 0.02 | 0.05 | +132.6% | ❌ |
| s100.pipeline.stage.duration | 124.71 | 159.39 | +27.8% | ❌ |
| s100.pipeline.stage.instructions.count | 0.00 | 0.00 | N/A | ▫️ |
| s100.pipeline.stage.instructions.count | 0.00 | 0.00 | N/A | ▫️ |
| s100.pipeline.stage.instructions.count | 0.00 | 0.00 | N/A | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 6.00 | 6.00 | +0.0% | ▫️ |
| s100.portrayal.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.render.frame.duration | 0.02 | 0.03 | +58.0% | ❌ |
| s100.render.instructions.processed.count | 0.00 | 0.00 | N/A | ▫️ |
| s100.xslt.transform.duration | 25.62 | 41.34 | +61.4% | ❌ |

---
*Generated by EncDotNet.S100.PerfReport gate command*
