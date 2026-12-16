# Performance Gate

✅ **PASSED** — no regressions.

Threshold: **10.0%**, MAD multiplier (k): **3.0**, retry-zone mult: **2.0×**

## Scenario summary

| Scenario | Status | Δ median (%) | z (Δ/MAD) | Base median (ms) | Samples (b/c) |
|----------|--------|--------------|-----------|------------------|---------------|
| area-encounters | ✅ pass | +8.3 | +1.07 | 177.51 | 20/20 |
| exchange-set-open | ✅ pass | -18.0 | -0.30 | 0.96 | 20/20 |
| s101-pick-warm | ✅ pass | +3.1 | +0.30 | 0.09 | 5/5 |
| s101-portray-cold | ✅ pass | +11.9 | +0.75 | 128.96 | 20/20 |
| s101-portray-warm | ✅ pass | -5.1 | -0.99 | 0.60 | 20/20 |
| s101-real-cold | ✅ pass | +9.9 | +0.93 | 0.04 | 5/5 |
| s101-real-warm | ✅ pass | -47.6 | -5.60 | 0.08 | 5/5 |
| s101-render-repeat | ✅ pass | -6.3 | -0.33 | 5.21 | 20/20 |
| s101-render-warm | ✅ pass | +4.4 | +0.54 | 0.54 | 20/20 |
| s102-coverage | ✅ pass | +3.0 | +0.27 | 1.35 | 20/20 |
| s102-coverage-open | ✅ pass | +16.2 | +1.63 | 1.52 | 20/20 |
| s102-coverage-render-large | ✅ pass | -2.0 | -0.13 | 116.82 | 20/20 |
| s102-coverage-render-repeat | ✅ pass | +3.7 | +0.81 | 833.17 | 20/20 |
| s102-coverage-viewport-fit | ✅ pass | +7.0 | +0.79 | 83.01 | 20/20 |
| s102-coverage-viewport-zoomed-in | ✅ pass | -2.3 | -0.18 | 1.17 | 20/20 |
| s102-coverage-viewport-zoomed-out | ✅ pass | -1.9 | -0.56 | 5.27 | 20/20 |
| s102-real-warm | ✅ pass | -39.8 | -2.91 | 0.05 | 5/5 |
| s111-arrow-repeat | ✅ pass | +2.8 | +0.20 | 13.52 | 20/20 |
| s111-real-warm | ✅ pass | -30.5 | -1.73 | 0.04 | 5/5 |
| s124-vector | ✅ pass | -11.2 | -1.53 | 0.62 | 20/20 |
| s201-vector | ✅ pass | +14.8 | +1.38 | 0.34 | 20/20 |

## area-encounters

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 177.51 | 192.26 |
| Baseline MAD (ms) | 13.72 | — |
| Δ median | — | +8.3% |
| z (Δ/MAD) | — | +1.07 |

## exchange-set-open

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 0.96 | 0.79 |
| Baseline MAD (ms) | 0.58 | — |
| Δ median | — | -18.0% |
| z (Δ/MAD) | — | -0.30 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.asset.read | 63.49 | 71.04 | +11.9% | ❌ |
| s100.exchangeset.parse | 68.08 | 83.26 | +22.3% | ❌ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.asset.read.duration | 0.58 | 0.47 | -19.1% | ✅ |

## s101-pick-warm

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 5 | 5 |
| Median (ms) | 0.09 | 0.10 |
| Baseline MAD (ms) | 0.01 | — |
| Δ median | — | +3.1% |
| z (Δ/MAD) | — | +0.30 |

## s101-portray-cold

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 128.96 | 144.37 |
| Baseline MAD (ms) | 20.49 | — |
| Δ median | — | +11.9% |
| z (Δ/MAD) | — | +0.75 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.cell.pattern_clip | 279.46 | 313.77 | +12.3% | ❌ |
| s100.cell.portray | 3337.78 | 3508.78 | +5.1% | ❌ |
| s100.cell.scene_build | 4606.79 | 4808.82 | +4.4% | ▫️ |
| s100.featurecatalogue.parse | 254.07 | 218.83 | -13.9% | ✅ |
| s100.lua.execute | 2419.01 | 2614.70 | +8.1% | ❌ |
| s100.lua.rule.invoke | 1073.30 | 1141.20 | +6.3% | ❌ |
| s100.pipeline.vector.execute_rules | 2487.27 | 2690.67 | +8.2% | ❌ |
| s100.pipeline.vector.stage.lua | 2429.82 | 2624.71 | +8.0% | ❌ |
| s100.pipeline.vector.stage.rule_select | 26.99 | 37.18 | +37.8% | ❌ |
| s100.pipeline.vector.stage.sort | 11.43 | 11.27 | -1.5% | ▫️ |
| s100.pipeline.vector.stage.viewing_groups | 6.95 | 7.29 | +4.8% | ▫️ |
| s100.render.frame | 4389.38 | 4594.18 | +4.7% | ▫️ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.hit.count | 6.00 | 6.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.lua.execute.duration | 526.61 | 551.97 | +4.8% | ▫️ |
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
| s100.lua.rule.invoke.duration | 228.47 | 260.07 | +13.8% | ❌ |
| s100.lua.rule.invoke.duration | 9.66 | 6.21 | -35.8% | ✅ |
| s100.lua.source.cache.hit.count | 1302.00 | 1302.00 | +0.0% | ▫️ |
| s100.lua.source.cache.miss.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.pattern.cache.miss.count | 14.00 | 14.00 | +0.0% | ▫️ |
| s100.pipeline.features.in | 84.00 | 84.00 | +0.0% | ▫️ |
| s100.pipeline.stage.duration | 529.84 | 553.87 | +4.5% | ▫️ |
| s100.pipeline.stage.duration | 4.51 | 4.45 | -1.2% | ▫️ |
| s100.pipeline.stage.duration | 2.26 | 2.25 | -0.4% | ▫️ |
| s100.pipeline.stage.duration | 1.35 | 1.39 | +2.9% | ▫️ |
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
| s100.render.frame.duration | 870.06 | 915.61 | +5.2% | ❌ |
| s100.render.instructions.processed.count | 273.00 | 273.00 | +0.0% | ▫️ |
| s100.symbol.cache.hit.count | 49.00 | 49.00 | +0.0% | ▫️ |
| s100.symbol.cache.miss.count | 77.00 | 77.00 | +0.0% | ▫️ |
| s100.symbol.resolve.duration | 0.29 | 0.11 | -62.2% | ✅ |
| s100.symbol.resolve.duration | 20.58 | 23.85 | +15.9% | ❌ |

## s101-portray-warm

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 0.60 | 0.57 |
| Baseline MAD (ms) | 0.03 | — |
| Δ median | — | -5.1% |
| z (Δ/MAD) | — | -0.99 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.cell.pattern_clip | 0.09 | 0.10 | +3.7% | ▫️ |
| s100.cell.portray | 201.53 | 199.31 | -1.1% | ▫️ |
| s100.cell.scene_build | 433.46 | 415.59 | -4.1% | ▫️ |
| s100.lua.execute | 186.49 | 185.96 | -0.3% | ▫️ |
| s100.lua.rule.invoke | 82.97 | 81.85 | -1.4% | ▫️ |
| s100.pipeline.vector.execute_rules | 188.20 | 187.54 | -0.3% | ▫️ |
| s100.pipeline.vector.stage.lua | 186.77 | 186.29 | -0.3% | ▫️ |
| s100.pipeline.vector.stage.rule_select | 0.59 | 0.47 | -20.4% | ✅ |
| s100.pipeline.vector.stage.sort | 0.24 | 0.21 | -12.1% | ✅ |
| s100.pipeline.vector.stage.viewing_groups | 1.15 | 1.08 | -5.7% | ▫️ |
| s100.render.frame | 416.09 | 399.67 | -3.9% | ▫️ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.lua.execute.duration | 30.17 | 39.87 | +32.2% | ❌ |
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
| s100.lua.rule.invoke.duration | 13.21 | 16.20 | +22.6% | ❌ |
| s100.lua.rule.invoke.duration | 0.38 | 0.43 | +13.3% | ❌ |
| s100.lua.source.cache.hit.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.pattern.cache.miss.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.pipeline.features.in | 12.00 | 12.00 | +0.0% | ▫️ |
| s100.pipeline.stage.duration | 30.21 | 39.94 | +32.2% | ❌ |
| s100.pipeline.stage.duration | 0.10 | 0.11 | +13.1% | ❌ |
| s100.pipeline.stage.duration | 0.03 | 0.03 | +13.4% | ❌ |
| s100.pipeline.stage.duration | 0.21 | 0.18 | -11.1% | ✅ |
| s100.pipeline.stage.instructions.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 273.00 | 273.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 14.00 | 14.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 91.00 | 91.00 | +0.0% | ▫️ |
| s100.render.frame.duration | 91.97 | 86.97 | -5.4% | ▫️ |
| s100.render.instructions.processed.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.symbol.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.symbol.cache.miss.count | 11.00 | 11.00 | +0.0% | ▫️ |
| s100.symbol.resolve.duration | 0.01 | 0.01 | -0.9% | ▫️ |
| s100.symbol.resolve.duration | 1.64 | 1.70 | +3.7% | ▫️ |

## s101-real-cold

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 5 | 5 |
| Median (ms) | 0.04 | 0.05 |
| Baseline MAD (ms) | 0.00 | — |
| Δ median | — | +9.9% |
| z (Δ/MAD) | — | +0.93 |

## s101-real-warm

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 5 | 5 |
| Median (ms) | 0.08 | 0.04 |
| Baseline MAD (ms) | 0.01 | — |
| Δ median | — | -47.6% |
| z (Δ/MAD) | — | -5.60 |

## s101-render-repeat

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 5.21 | 4.89 |
| Baseline MAD (ms) | 0.98 | — |
| Δ median | — | -6.3% |
| z (Δ/MAD) | — | -0.33 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.cell.pattern_clip | 0.13 | 0.14 | +11.6% | ❌ |
| s100.cell.portray | 291.28 | 286.73 | -1.6% | ▫️ |
| s100.cell.scene_build | 626.54 | 590.90 | -5.7% | ▫️ |
| s100.lua.execute | 210.20 | 194.73 | -7.4% | ▫️ |
| s100.lua.rule.invoke | 82.01 | 77.34 | -5.7% | ▫️ |
| s100.pipeline.vector.execute_rules | 214.07 | 196.16 | -8.4% | ▫️ |
| s100.pipeline.vector.stage.lua | 210.55 | 194.99 | -7.4% | ▫️ |
| s100.pipeline.vector.stage.rule_select | 0.49 | 0.45 | -7.4% | ▫️ |
| s100.pipeline.vector.stage.sort | 0.17 | 0.14 | -20.0% | ✅ |
| s100.pipeline.vector.stage.viewing_groups | 6.80 | 11.07 | +62.9% | ❌ |
| s100.render.frame | 441.23 | 449.91 | +2.0% | ▫️ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.hit.count | 70.00 | 70.00 | +0.0% | ▫️ |
| s100.lua.execute.duration | 41.12 | 57.96 | +41.0% | ❌ |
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
| s100.lua.rule.invoke.duration | 18.77 | 16.37 | -12.8% | ✅ |
| s100.lua.rule.invoke.duration | 0.44 | 0.32 | -26.7% | ✅ |
| s100.lua.source.cache.hit.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.pattern.cache.hit.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.pattern.cache.miss.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.pipeline.features.in | 12.00 | 12.00 | +0.0% | ▫️ |
| s100.pipeline.stage.duration | 41.18 | 58.01 | +40.9% | ❌ |
| s100.pipeline.stage.duration | 0.09 | 0.08 | -3.0% | ▫️ |
| s100.pipeline.stage.duration | 0.02 | 0.02 | -19.8% | ✅ |
| s100.pipeline.stage.duration | 0.98 | 0.85 | -13.1% | ✅ |
| s100.pipeline.stage.instructions.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 2730.00 | 2730.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 140.00 | 140.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 70.00 | 70.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 910.00 | 910.00 | +0.0% | ▫️ |
| s100.render.frame.duration | 102.04 | 90.89 | -10.9% | ✅ |
| s100.render.instructions.processed.count | 78.00 | 39.00 | -50.0% | ✅ |
| s100.symbol.cache.hit.count | 25.00 | 7.00 | -72.0% | ✅ |
| s100.symbol.cache.miss.count | 11.00 | 11.00 | +0.0% | ▫️ |
| s100.symbol.resolve.duration | 0.05 | 0.01 | -72.9% | ✅ |
| s100.symbol.resolve.duration | 2.15 | 1.74 | -19.0% | ✅ |

## s101-render-warm

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 0.54 | 0.56 |
| Baseline MAD (ms) | 0.04 | — |
| Δ median | — | +4.4% |
| z (Δ/MAD) | — | +0.54 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.cell.pattern_clip | 0.11 | 0.12 | +9.6% | ❌ |
| s100.cell.portray | 391.25 | 471.73 | +20.6% | ❌ |
| s100.cell.scene_build | 590.56 | 506.08 | -14.3% | ✅ |
| s100.lua.execute | 372.51 | 451.24 | +21.1% | ❌ |
| s100.lua.rule.invoke | 225.44 | 234.78 | +4.1% | ▫️ |
| s100.pipeline.vector.execute_rules | 378.48 | 457.53 | +20.9% | ❌ |
| s100.pipeline.vector.stage.lua | 372.90 | 451.51 | +21.1% | ❌ |
| s100.pipeline.vector.stage.rule_select | 2.54 | 0.84 | -66.7% | ✅ |
| s100.pipeline.vector.stage.sort | 0.17 | 0.17 | -0.5% | ▫️ |
| s100.pipeline.vector.stage.viewing_groups | 1.02 | 0.86 | -15.9% | ✅ |
| s100.render.frame | 567.19 | 491.85 | -13.3% | ✅ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.lua.execute.duration | 97.42 | 144.91 | +48.7% | ❌ |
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
| s100.lua.rule.invoke.duration | 67.62 | 64.50 | -4.6% | ▫️ |
| s100.lua.rule.invoke.duration | 0.47 | 4.67 | +888.5% | ❌ |
| s100.lua.source.cache.hit.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.pattern.cache.miss.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.pipeline.features.in | 12.00 | 12.00 | +0.0% | ▫️ |
| s100.pipeline.stage.duration | 97.52 | 144.96 | +48.6% | ❌ |
| s100.pipeline.stage.duration | 0.07 | 0.08 | +19.3% | ❌ |
| s100.pipeline.stage.duration | 0.03 | 0.03 | -24.3% | ✅ |
| s100.pipeline.stage.duration | 0.11 | 0.11 | +1.3% | ▫️ |
| s100.pipeline.stage.instructions.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 273.00 | 273.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 14.00 | 14.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 91.00 | 91.00 | +0.0% | ▫️ |
| s100.render.frame.duration | 211.27 | 117.05 | -44.6% | ✅ |
| s100.render.instructions.processed.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.symbol.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.symbol.cache.miss.count | 11.00 | 11.00 | +0.0% | ▫️ |
| s100.symbol.resolve.duration | 0.02 | 0.01 | -29.4% | ✅ |
| s100.symbol.resolve.duration | 2.32 | 1.68 | -27.6% | ✅ |

## s102-coverage

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 1.35 | 1.39 |
| Baseline MAD (ms) | 0.15 | — |
| Δ median | — | +3.0% |
| z (Δ/MAD) | — | +0.27 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.coverage.pyramid.build | 5.77 | 6.97 | +20.7% | ❌ |
| s100.dataset.open | 368.48 | 438.87 | +19.1% | ❌ |
| s100.hdf5.dataset.read | 180.13 | 199.54 | +10.8% | ❌ |
| s100.hdf5.file.open | 103.83 | 112.18 | +8.0% | ❌ |
| s100.hdf5.open | 38.04 | 48.01 | +26.2% | ❌ |
| s100.pipeline.coverage.process | 51.70 | 67.03 | +29.6% | ❌ |
| s100.pipeline.coverage.stage.read | 9.50 | 10.71 | +12.7% | ❌ |
| s100.pipeline.coverage.stage.resolve | 35.90 | 50.01 | +39.3% | ❌ |
| s100.render.coverage.build | 45.17 | 44.52 | -1.4% | ▫️ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 4557.00 | 4557.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 0.00 | 0.00 | N/A | ▫️ |
| s100.coverage.pyramid.build.duration | 0.86 | 1.17 | +37.2% | ❌ |
| s100.hdf5.read.bytes | 5208.00 | 5208.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 37.10 | 39.06 | +5.3% | ❌ |
| s100.hdf5.read.duration | 35.79 | 35.09 | -2.0% | ▫️ |
| s100.hdf5.read.duration | 7.16 | 7.09 | -0.9% | ▫️ |
| s100.pipeline.duration | 10.62 | 10.82 | +1.9% | ▫️ |
| s100.pipeline.stage.duration | 1.47 | 1.70 | +15.2% | ❌ |
| s100.pipeline.stage.duration | 7.42 | 7.13 | -3.9% | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |

## s102-coverage-open

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 1.52 | 1.76 |
| Baseline MAD (ms) | 0.15 | — |
| Δ median | — | +16.2% |
| z (Δ/MAD) | — | +1.63 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.dataset.open | 50.96 | 74.17 | +45.6% | ❌ |
| s100.hdf5.dataset.read | 11.67 | 24.01 | +105.8% | ❌ |
| s100.hdf5.file.open | 22.24 | 27.65 | +24.3% | ❌ |
| s100.hdf5.open | 3.15 | 4.17 | +32.4% | ❌ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.hdf5.read.bytes | 36456.00 | 36456.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 3.92 | 6.22 | +58.7% | ❌ |
| s100.hdf5.read.duration | 1.78 | 15.52 | +772.3% | ❌ |
| s100.hdf5.read.duration | 0.46 | 0.51 | +10.0% | ❌ |

## s102-coverage-render-large

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 116.82 | 114.48 |
| Baseline MAD (ms) | 17.52 | — |
| Δ median | — | -2.0% |
| z (Δ/MAD) | — | -0.13 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.coverage.pyramid.build | 204.49 | 251.41 | +22.9% | ❌ |
| s100.dataset.open | 139.01 | 161.65 | +16.3% | ❌ |
| s100.hdf5.dataset.read | 33.69 | 37.83 | +12.3% | ❌ |
| s100.hdf5.file.open | 16.25 | 24.83 | +52.7% | ❌ |
| s100.hdf5.open | 6.62 | 6.08 | -8.1% | ▫️ |
| s100.pipeline.coverage.process | 416.27 | 423.96 | +1.8% | ▫️ |
| s100.pipeline.coverage.stage.read | 380.61 | 387.81 | +1.9% | ▫️ |
| s100.pipeline.coverage.stage.resolve | 28.87 | 29.72 | +3.0% | ▫️ |
| s100.render.coverage.build | 3846.56 | 3974.98 | +3.3% | ▫️ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 7000000.00 | 7000000.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 0.00 | 0.00 | N/A | ▫️ |
| s100.coverage.pyramid.build.duration | 37.98 | 72.22 | +90.2% | ❌ |
| s100.hdf5.read.bytes | 8000000.00 | 8000000.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 0.22 | 0.37 | +69.1% | ❌ |
| s100.hdf5.read.duration | 5.31 | 11.42 | +115.0% | ❌ |
| s100.hdf5.read.duration | 1.05 | 1.31 | +24.2% | ❌ |
| s100.pipeline.duration | 84.92 | 84.52 | -0.5% | ▫️ |
| s100.pipeline.stage.duration | 78.21 | 77.81 | -0.5% | ▫️ |
| s100.pipeline.stage.duration | 5.14 | 5.17 | +0.6% | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |

## s102-coverage-render-repeat

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 833.17 | 864.15 |
| Baseline MAD (ms) | 38.27 | — |
| Δ median | — | +3.7% |
| z (Δ/MAD) | — | +0.81 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.coverage.pyramid.build | 212.28 | 212.51 | +0.1% | ▫️ |
| s100.dataset.open | 83.79 | 66.94 | -20.1% | ✅ |
| s100.hdf5.dataset.read | 26.12 | 21.35 | -18.3% | ✅ |
| s100.hdf5.file.open | 1.34 | 1.23 | -7.7% | ▫️ |
| s100.hdf5.open | 2.20 | 2.57 | +16.9% | ❌ |
| s100.pipeline.coverage.process | 3533.22 | 4184.19 | +18.4% | ❌ |
| s100.pipeline.coverage.stage.read | 3302.26 | 3882.74 | +17.6% | ❌ |
| s100.pipeline.coverage.stage.resolve | 182.82 | 216.74 | +18.6% | ❌ |
| s100.render.coverage.build | 28774.78 | 34060.52 | +18.4% | ❌ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 70000000.00 | 70000000.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 0.00 | 0.00 | N/A | ▫️ |
| s100.coverage.pyramid.build.duration | 40.25 | 37.70 | -6.3% | ▫️ |
| s100.hdf5.read.bytes | 8000000.00 | 8000000.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 0.26 | 0.21 | -19.3% | ✅ |
| s100.hdf5.read.duration | 5.16 | 5.50 | +6.5% | ❌ |
| s100.hdf5.read.duration | 0.41 | 0.38 | -7.4% | ▫️ |
| s100.pipeline.duration | 678.67 | 974.20 | +43.5% | ❌ |
| s100.pipeline.stage.duration | 629.13 | 909.73 | +44.6% | ❌ |
| s100.pipeline.stage.duration | 37.39 | 54.59 | +46.0% | ❌ |
| s100.portrayal.cache.hit.count | 70.00 | 70.00 | +0.0% | ▫️ |

## s102-coverage-viewport-fit

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 83.01 | 88.82 |
| Baseline MAD (ms) | 7.37 | — |
| Δ median | — | +7.0% |
| z (Δ/MAD) | — | +0.79 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.coverage.pyramid.build | 185.11 | 194.28 | +5.0% | ▫️ |
| s100.dataset.open | 65.30 | 72.11 | +10.4% | ❌ |
| s100.hdf5.dataset.read | 23.40 | 21.57 | -7.8% | ▫️ |
| s100.hdf5.file.open | 2.87 | 1.13 | -60.5% | ✅ |
| s100.hdf5.open | 2.18 | 2.23 | +2.2% | ▫️ |
| s100.pipeline.coverage.process | 318.54 | 401.79 | +26.1% | ❌ |
| s100.pipeline.coverage.stage.read | 305.57 | 388.05 | +27.0% | ❌ |
| s100.pipeline.coverage.stage.resolve | 9.45 | 9.66 | +2.2% | ▫️ |
| s100.render.coverage.build | 2491.70 | 2904.81 | +16.6% | ❌ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 7000000.00 | 7000000.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 0.00 | 0.00 | N/A | ▫️ |
| s100.coverage.pyramid.build.duration | 44.97 | 39.48 | -12.2% | ✅ |
| s100.hdf5.read.bytes | 8000000.00 | 8000000.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 0.28 | 0.23 | -19.2% | ✅ |
| s100.hdf5.read.duration | 5.52 | 7.61 | +37.7% | ❌ |
| s100.hdf5.read.duration | 0.42 | 0.44 | +6.1% | ❌ |
| s100.pipeline.duration | 58.16 | 65.59 | +12.8% | ❌ |
| s100.pipeline.stage.duration | 55.59 | 63.27 | +13.8% | ❌ |
| s100.pipeline.stage.duration | 1.80 | 1.83 | +1.5% | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |

## s102-coverage-viewport-zoomed-in

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 1.17 | 1.15 |
| Baseline MAD (ms) | 0.15 | — |
| Δ median | — | -2.3% |
| z (Δ/MAD) | — | -0.18 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.coverage.pyramid.build | 44.77 | 40.06 | -10.5% | ✅ |
| s100.dataset.open | 58.45 | 86.82 | +48.5% | ❌ |
| s100.hdf5.dataset.read | 17.17 | 26.84 | +56.3% | ❌ |
| s100.hdf5.file.open | 0.83 | 0.88 | +5.8% | ❌ |
| s100.hdf5.open | 1.39 | 1.74 | +25.2% | ❌ |
| s100.pipeline.coverage.process | 11.53 | 14.30 | +24.0% | ❌ |
| s100.pipeline.coverage.stage.read | 3.14 | 3.16 | +0.6% | ▫️ |
| s100.pipeline.coverage.stage.resolve | 7.07 | 9.99 | +41.3% | ❌ |
| s100.render.coverage.build | 26.93 | 35.66 | +32.4% | ❌ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 70000.00 | 70000.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 0.00 | 0.00 | N/A | ▫️ |
| s100.coverage.pyramid.build.duration | 5.01 | 14.54 | +190.4% | ❌ |
| s100.hdf5.read.bytes | 8000000.00 | 8000000.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 0.14 | 0.15 | +10.6% | ❌ |
| s100.hdf5.read.duration | 4.50 | 3.43 | -23.9% | ✅ |
| s100.hdf5.read.duration | 0.21 | 0.35 | +66.0% | ❌ |
| s100.pipeline.duration | 1.51 | 2.02 | +33.9% | ❌ |
| s100.pipeline.stage.duration | 0.46 | 0.66 | +45.4% | ❌ |
| s100.pipeline.stage.duration | 0.95 | 1.21 | +27.6% | ❌ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |

## s102-coverage-viewport-zoomed-out

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 5.27 | 5.17 |
| Baseline MAD (ms) | 0.18 | — |
| Δ median | — | -1.9% |
| z (Δ/MAD) | — | -0.56 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.coverage.pyramid.build | 56.16 | 54.45 | -3.0% | ▫️ |
| s100.dataset.open | 65.71 | 79.83 | +21.5% | ❌ |
| s100.hdf5.dataset.read | 16.95 | 22.80 | +34.5% | ❌ |
| s100.hdf5.file.open | 0.84 | 0.80 | -4.0% | ▫️ |
| s100.hdf5.open | 1.35 | 4.66 | +245.1% | ❌ |
| s100.pipeline.coverage.process | 55.74 | 58.39 | +4.7% | ▫️ |
| s100.pipeline.coverage.stage.read | 46.61 | 45.69 | -2.0% | ▫️ |
| s100.pipeline.coverage.stage.resolve | 6.75 | 6.49 | -3.9% | ▫️ |
| s100.render.coverage.build | 152.46 | 161.23 | +5.8% | ❌ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 437500.00 | 437500.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 14.00 | 14.00 | +0.0% | ▫️ |
| s100.coverage.pyramid.build.duration | 11.31 | 24.31 | +115.0% | ❌ |
| s100.hdf5.read.bytes | 8000000.00 | 8000000.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 0.16 | 0.19 | +20.9% | ❌ |
| s100.hdf5.read.duration | 4.19 | 6.18 | +47.7% | ❌ |
| s100.hdf5.read.duration | 0.21 | 0.29 | +34.8% | ❌ |
| s100.pipeline.duration | 10.81 | 14.65 | +35.5% | ❌ |
| s100.pipeline.stage.duration | 9.05 | 8.75 | -3.2% | ▫️ |
| s100.pipeline.stage.duration | 1.39 | 1.32 | -5.3% | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |

## s102-real-warm

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 5 | 5 |
| Median (ms) | 0.05 | 0.03 |
| Baseline MAD (ms) | 0.01 | — |
| Δ median | — | -39.8% |
| z (Δ/MAD) | — | -2.91 |

## s111-arrow-repeat

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 13.52 | 13.90 |
| Baseline MAD (ms) | 1.94 | — |
| Δ median | — | +2.8% |
| z (Δ/MAD) | — | +0.20 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.dataset.open | 132.54 | 102.38 | -22.8% | ✅ |
| s100.hdf5.dataset.read | 45.89 | 58.66 | +27.8% | ❌ |
| s100.hdf5.file.open | 6.21 | 3.89 | -37.4% | ✅ |
| s100.hdf5.open | 1.95 | 1.59 | -18.8% | ✅ |
| s100.pipeline.coverage.process | 113.81 | 129.54 | +13.8% | ❌ |
| s100.pipeline.coverage.stage.read | 91.57 | 110.64 | +20.8% | ❌ |
| s100.pipeline.coverage.stage.resolve | 6.39 | 5.51 | -13.8% | ✅ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 196630.00 | 196630.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 0.00 | 0.00 | N/A | ▫️ |
| s100.hdf5.read.bytes | 22472.00 | 22472.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 16.23 | 10.50 | -35.3% | ✅ |
| s100.hdf5.read.duration | 11.76 | 24.33 | +106.8% | ❌ |
| s100.hdf5.read.duration | 0.30 | 0.23 | -23.6% | ✅ |
| s100.pipeline.duration | 28.00 | 41.09 | +46.8% | ❌ |
| s100.pipeline.stage.duration | 23.89 | 36.48 | +52.7% | ❌ |
| s100.pipeline.stage.duration | 0.88 | 0.90 | +2.4% | ▫️ |
| s100.portrayal.cache.hit.count | 70.00 | 70.00 | +0.0% | ▫️ |

## s111-real-warm

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 5 | 5 |
| Median (ms) | 0.04 | 0.03 |
| Baseline MAD (ms) | 0.01 | — |
| Δ median | — | -30.5% |
| z (Δ/MAD) | — | -1.73 |

## s124-vector

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 0.62 | 0.55 |
| Baseline MAD (ms) | 0.05 | — |
| Δ median | — | -11.2% |
| z (Δ/MAD) | — | -1.53 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.cell.portray | 472.76 | 497.76 | +5.3% | ❌ |
| s100.cell.scene_build | 10.81 | 10.50 | -2.9% | ▫️ |
| s100.dataset.open | 47.40 | 48.55 | +2.4% | ▫️ |
| s100.featurecatalogue.parse | 42.55 | 27.19 | -36.1% | ✅ |
| s100.pipeline.vector.process | 340.65 | 367.14 | +7.8% | ❌ |
| s100.pipeline.vector.stage.assemble | 8.64 | 8.64 | +0.1% | ▫️ |
| s100.pipeline.vector.stage.feature_xml | 15.51 | 15.65 | +0.9% | ▫️ |
| s100.pipeline.vector.stage.rule_select | 5.27 | 7.63 | +44.7% | ❌ |
| s100.pipeline.vector.stage.sort | 0.30 | 0.28 | -6.8% | ▫️ |
| s100.pipeline.vector.stage.viewing_groups | 0.62 | 0.60 | -2.9% | ▫️ |
| s100.pipeline.vector.stage.xslt | 308.01 | 331.99 | +7.8% | ❌ |
| s100.render.frame | 1.98 | 2.22 | +11.9% | ❌ |
| s100.xslt.compile | 212.39 | 230.18 | +8.4% | ❌ |
| s100.xslt.transform | 75.43 | 79.29 | +5.1% | ❌ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.pipeline.drawinginstructions.out | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.pipeline.duration | 69.53 | 79.20 | +13.9% | ❌ |
| s100.pipeline.features.in | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.pipeline.stage.duration | 1.36 | 1.96 | +44.5% | ❌ |
| s100.pipeline.stage.duration | 2.63 | 3.50 | +33.1% | ❌ |
| s100.pipeline.stage.duration | 0.94 | 3.21 | +241.8% | ❌ |
| s100.pipeline.stage.duration | 0.04 | 0.05 | +32.6% | ❌ |
| s100.pipeline.stage.duration | 0.16 | 0.09 | -43.5% | ✅ |
| s100.pipeline.stage.duration | 64.06 | 69.81 | +9.0% | ❌ |
| s100.pipeline.stage.instructions.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 6.00 | 6.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 6.00 | 6.00 | +0.0% | ▫️ |
| s100.portrayal.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.portrayal.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.render.frame.duration | 0.30 | 0.46 | +51.6% | ❌ |
| s100.render.instructions.processed.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.symbol.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.symbol.resolve.duration | 0.23 | 0.37 | +56.2% | ❌ |
| s100.xslt.transform.duration | 13.29 | 16.82 | +26.5% | ❌ |

## s201-vector

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 0.34 | 0.39 |
| Baseline MAD (ms) | 0.04 | — |
| Δ median | — | +14.8% |
| z (Δ/MAD) | — | +1.38 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.cell.portray | 921.08 | 960.99 | +4.3% | ▫️ |
| s100.cell.scene_build | 4.29 | 4.86 | +13.3% | ❌ |
| s100.dataset.open | 25.12 | 34.16 | +36.0% | ❌ |
| s100.featurecatalogue.parse | 102.33 | 132.13 | +29.1% | ❌ |
| s100.pipeline.vector.process | 891.43 | 928.18 | +4.1% | ▫️ |
| s100.pipeline.vector.stage.assemble | 0.19 | 0.14 | -26.8% | ✅ |
| s100.pipeline.vector.stage.feature_xml | 99.99 | 142.63 | +42.6% | ❌ |
| s100.pipeline.vector.stage.rule_select | 1.48 | 3.27 | +121.5% | ❌ |
| s100.pipeline.vector.stage.sort | 0.24 | 0.30 | +24.0% | ❌ |
| s100.pipeline.vector.stage.viewing_groups | 0.21 | 0.25 | +14.7% | ❌ |
| s100.pipeline.vector.stage.xslt | 786.99 | 779.94 | -0.9% | ▫️ |
| s100.render.frame | 0.52 | 0.46 | -10.9% | ✅ |
| s100.xslt.compile | 631.08 | 612.10 | -3.0% | ▫️ |
| s100.xslt.transform | 152.84 | 164.64 | +7.7% | ❌ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.pipeline.drawinginstructions.out | 0.00 | 0.00 | N/A | ▫️ |
| s100.pipeline.duration | 196.58 | 186.62 | -5.1% | ▫️ |
| s100.pipeline.features.in | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.pipeline.stage.duration | 0.01 | 0.01 | +5.8% | ❌ |
| s100.pipeline.stage.duration | 17.10 | 26.58 | +55.4% | ❌ |
| s100.pipeline.stage.duration | 0.33 | 0.33 | -0.6% | ▫️ |
| s100.pipeline.stage.duration | 0.05 | 0.05 | -5.3% | ▫️ |
| s100.pipeline.stage.duration | 0.04 | 0.04 | -15.6% | ✅ |
| s100.pipeline.stage.duration | 178.59 | 159.29 | -10.8% | ✅ |
| s100.pipeline.stage.instructions.count | 0.00 | 0.00 | N/A | ▫️ |
| s100.pipeline.stage.instructions.count | 0.00 | 0.00 | N/A | ▫️ |
| s100.pipeline.stage.instructions.count | 0.00 | 0.00 | N/A | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 6.00 | 6.00 | +0.0% | ▫️ |
| s100.portrayal.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.render.frame.duration | 0.02 | 0.02 | +9.2% | ❌ |
| s100.render.instructions.processed.count | 0.00 | 0.00 | N/A | ▫️ |
| s100.xslt.transform.duration | 31.17 | 36.89 | +18.3% | ❌ |

---
*Generated by EncDotNet.S100.PerfReport gate command*
