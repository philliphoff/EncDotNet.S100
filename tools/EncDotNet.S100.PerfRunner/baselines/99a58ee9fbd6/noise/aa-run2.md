# Performance Gate

✅ **PASSED** — no regressions.

Threshold: **10.0%**, MAD multiplier (k): **3.0**, retry-zone mult: **2.0×**

## Scenario summary

| Scenario | Status | Δ median (%) | z (Δ/MAD) | Base median (ms) | Samples (b/c) |
|----------|--------|--------------|-----------|------------------|---------------|
| area-encounters | ✅ pass | +10.6 | +0.75 | 200.30 | 20/20 |
| exchange-set-open | ✅ pass | +8.4 | +0.40 | 0.70 | 20/20 |
| s101-pick-warm | ✅ pass | +10.9 | +1.41 | 0.10 | 5/5 |
| s101-portray-cold | ✅ pass | +0.6 | +0.05 | 158.59 | 20/20 |
| s101-portray-warm | ✅ pass | -13.8 | -0.98 | 0.58 | 20/20 |
| s101-real-cold | ✅ pass | -6.9 | -0.59 | 0.04 | 5/5 |
| s101-real-warm | ✅ pass | +27.6 | +1.28 | 0.04 | 5/5 |
| s101-render-repeat | ✅ pass | -2.1 | -0.12 | 4.06 | 20/20 |
| s101-render-warm | ✅ pass | +6.1 | +0.31 | 0.49 | 20/20 |
| s102-coverage | ✅ pass | -3.5 | -0.21 | 1.35 | 20/20 |
| s102-coverage-open | ✅ pass | -8.5 | -0.59 | 1.42 | 20/20 |
| s102-coverage-render-large | ✅ pass | -26.5 | -1.93 | 156.11 | 20/20 |
| s102-coverage-render-repeat | ✅ pass | -6.2 | -0.69 | 933.92 | 20/20 |
| s102-coverage-viewport-fit | ✅ pass | -14.8 | -1.21 | 105.00 | 20/20 |
| s102-coverage-viewport-zoomed-in | ✅ pass | -4.7 | -0.39 | 1.27 | 20/20 |
| s102-coverage-viewport-zoomed-out | ✅ pass | -13.7 | -0.80 | 6.43 | 20/20 |
| s102-real-warm | ✅ pass | -19.5 | -0.59 | 0.04 | 5/5 |
| s111-arrow-repeat | ✅ pass | +6.0 | +0.56 | 15.09 | 20/20 |
| s111-real-warm | ✅ pass | -15.8 | -0.79 | 0.04 | 5/5 |
| s124-vector | ✅ pass | -1.8 | -0.15 | 0.53 | 20/20 |
| s201-vector | ✅ pass | +35.4 | +3.43 | 0.37 | 20/20 |

## area-encounters

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 200.30 | 221.51 |
| Baseline MAD (ms) | 28.47 | — |
| Δ median | — | +10.6% |
| z (Δ/MAD) | — | +0.75 |

## exchange-set-open

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 0.70 | 0.76 |
| Baseline MAD (ms) | 0.15 | — |
| Δ median | — | +8.4% |
| z (Δ/MAD) | — | +0.40 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.asset.read | 82.65 | 68.02 | -17.7% | ✅ |
| s100.exchangeset.parse | 84.24 | 81.69 | -3.0% | ▫️ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.asset.read.duration | 0.29 | 0.45 | +58.2% | ❌ |

## s101-pick-warm

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 5 | 5 |
| Median (ms) | 0.10 | 0.11 |
| Baseline MAD (ms) | 0.01 | — |
| Δ median | — | +10.9% |
| z (Δ/MAD) | — | +1.41 |

## s101-portray-cold

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 158.59 | 159.61 |
| Baseline MAD (ms) | 22.45 | — |
| Δ median | — | +0.6% |
| z (Δ/MAD) | — | +0.05 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.cell.pattern_clip | 258.75 | 220.86 | -14.6% | ✅ |
| s100.cell.portray | 3491.77 | 3566.73 | +2.1% | ▫️ |
| s100.cell.scene_build | 4856.49 | 4814.54 | -0.9% | ▫️ |
| s100.featurecatalogue.parse | 236.39 | 270.91 | +14.6% | ❌ |
| s100.lua.execute | 2625.64 | 2632.96 | +0.3% | ▫️ |
| s100.lua.rule.invoke | 1229.54 | 1208.33 | -1.7% | ▫️ |
| s100.pipeline.vector.execute_rules | 2704.30 | 2695.75 | -0.3% | ▫️ |
| s100.pipeline.vector.stage.lua | 2634.59 | 2642.62 | +0.3% | ▫️ |
| s100.pipeline.vector.stage.rule_select | 22.35 | 25.23 | +12.9% | ❌ |
| s100.pipeline.vector.stage.sort | 22.20 | 10.20 | -54.1% | ✅ |
| s100.pipeline.vector.stage.viewing_groups | 6.84 | 6.62 | -3.1% | ▫️ |
| s100.render.frame | 4655.59 | 4613.23 | -0.9% | ▫️ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.hit.count | 6.00 | 6.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.lua.execute.duration | 504.86 | 553.42 | +9.6% | ❌ |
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
| s100.lua.rule.invoke.duration | 233.57 | 233.33 | -0.1% | ▫️ |
| s100.lua.rule.invoke.duration | 7.07 | 9.56 | +35.2% | ❌ |
| s100.lua.source.cache.hit.count | 1302.00 | 1302.00 | +0.0% | ▫️ |
| s100.lua.source.cache.miss.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.pattern.cache.miss.count | 14.00 | 14.00 | +0.0% | ▫️ |
| s100.pipeline.features.in | 84.00 | 84.00 | +0.0% | ▫️ |
| s100.pipeline.stage.duration | 506.64 | 556.73 | +9.9% | ❌ |
| s100.pipeline.stage.duration | 4.13 | 4.91 | +18.7% | ❌ |
| s100.pipeline.stage.duration | 4.51 | 2.50 | -44.4% | ✅ |
| s100.pipeline.stage.duration | 1.20 | 1.32 | +9.9% | ❌ |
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
| s100.render.frame.duration | 823.72 | 834.90 | +1.4% | ▫️ |
| s100.render.instructions.processed.count | 273.00 | 273.00 | +0.0% | ▫️ |
| s100.symbol.cache.hit.count | 49.00 | 49.00 | +0.0% | ▫️ |
| s100.symbol.cache.miss.count | 77.00 | 77.00 | +0.0% | ▫️ |
| s100.symbol.resolve.duration | 0.10 | 0.12 | +18.1% | ❌ |
| s100.symbol.resolve.duration | 18.70 | 16.90 | -9.6% | ▫️ |

## s101-portray-warm

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 0.58 | 0.50 |
| Baseline MAD (ms) | 0.08 | — |
| Δ median | — | -13.8% |
| z (Δ/MAD) | — | -0.98 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.cell.pattern_clip | 0.10 | 0.10 | -2.3% | ▫️ |
| s100.cell.portray | 276.07 | 272.40 | -1.3% | ▫️ |
| s100.cell.scene_build | 491.81 | 439.49 | -10.6% | ✅ |
| s100.lua.execute | 253.63 | 237.87 | -6.2% | ▫️ |
| s100.lua.rule.invoke | 95.12 | 94.66 | -0.5% | ▫️ |
| s100.pipeline.vector.execute_rules | 264.05 | 261.00 | -1.2% | ▫️ |
| s100.pipeline.vector.stage.lua | 253.87 | 238.13 | -6.2% | ▫️ |
| s100.pipeline.vector.stage.rule_select | 0.45 | 0.48 | +6.9% | ❌ |
| s100.pipeline.vector.stage.sort | 0.20 | 0.21 | +7.7% | ❌ |
| s100.pipeline.vector.stage.viewing_groups | 1.15 | 1.06 | -8.6% | ▫️ |
| s100.render.frame | 475.42 | 424.11 | -10.8% | ✅ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.lua.execute.duration | 55.58 | 38.48 | -30.8% | ✅ |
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
| s100.lua.rule.invoke.duration | 16.47 | 17.24 | +4.7% | ▫️ |
| s100.lua.rule.invoke.duration | 2.59 | 0.62 | -76.1% | ✅ |
| s100.lua.source.cache.hit.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.pattern.cache.miss.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.pipeline.features.in | 12.00 | 12.00 | +0.0% | ▫️ |
| s100.pipeline.stage.duration | 55.61 | 38.56 | -30.7% | ✅ |
| s100.pipeline.stage.duration | 0.10 | 0.09 | -3.3% | ▫️ |
| s100.pipeline.stage.duration | 0.03 | 0.03 | +13.2% | ❌ |
| s100.pipeline.stage.duration | 0.17 | 0.18 | +7.0% | ❌ |
| s100.pipeline.stage.instructions.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 273.00 | 273.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 14.00 | 14.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 91.00 | 91.00 | +0.0% | ▫️ |
| s100.render.frame.duration | 84.73 | 83.27 | -1.7% | ▫️ |
| s100.render.instructions.processed.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.symbol.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.symbol.cache.miss.count | 11.00 | 11.00 | +0.0% | ▫️ |
| s100.symbol.resolve.duration | 0.01 | 0.01 | +6.2% | ❌ |
| s100.symbol.resolve.duration | 1.97 | 1.60 | -18.8% | ✅ |

## s101-real-cold

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 5 | 5 |
| Median (ms) | 0.04 | 0.04 |
| Baseline MAD (ms) | 0.00 | — |
| Δ median | — | -6.9% |
| z (Δ/MAD) | — | -0.59 |

## s101-real-warm

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 5 | 5 |
| Median (ms) | 0.04 | 0.05 |
| Baseline MAD (ms) | 0.01 | — |
| Δ median | — | +27.6% |
| z (Δ/MAD) | — | +1.28 |

## s101-render-repeat

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 4.06 | 3.97 |
| Baseline MAD (ms) | 0.75 | — |
| Δ median | — | -2.1% |
| z (Δ/MAD) | — | -0.12 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.cell.pattern_clip | 0.15 | 0.12 | -20.5% | ✅ |
| s100.cell.portray | 337.59 | 354.01 | +4.9% | ▫️ |
| s100.cell.scene_build | 649.74 | 573.65 | -11.7% | ✅ |
| s100.lua.execute | 265.02 | 276.88 | +4.5% | ▫️ |
| s100.lua.rule.invoke | 113.10 | 81.34 | -28.1% | ✅ |
| s100.pipeline.vector.execute_rules | 269.56 | 278.35 | +3.3% | ▫️ |
| s100.pipeline.vector.stage.lua | 265.32 | 277.16 | +4.5% | ▫️ |
| s100.pipeline.vector.stage.rule_select | 0.49 | 0.48 | -2.0% | ▫️ |
| s100.pipeline.vector.stage.sort | 0.25 | 0.15 | -41.8% | ✅ |
| s100.pipeline.vector.stage.viewing_groups | 5.67 | 8.24 | +45.2% | ❌ |
| s100.render.frame | 492.40 | 451.04 | -8.4% | ▫️ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.hit.count | 70.00 | 70.00 | +0.0% | ▫️ |
| s100.lua.execute.duration | 36.19 | 37.38 | +3.3% | ▫️ |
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
| s100.lua.rule.invoke.duration | 15.26 | 16.44 | +7.8% | ❌ |
| s100.lua.rule.invoke.duration | 0.38 | 0.44 | +15.5% | ❌ |
| s100.lua.source.cache.hit.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.pattern.cache.hit.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.pattern.cache.miss.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.pipeline.features.in | 12.00 | 12.00 | +0.0% | ▫️ |
| s100.pipeline.stage.duration | 36.23 | 37.44 | +3.3% | ▫️ |
| s100.pipeline.stage.duration | 0.08 | 0.07 | -14.6% | ✅ |
| s100.pipeline.stage.duration | 0.02 | 0.02 | +10.1% | ❌ |
| s100.pipeline.stage.duration | 0.74 | 0.85 | +14.4% | ❌ |
| s100.pipeline.stage.instructions.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 2730.00 | 2730.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 140.00 | 140.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 70.00 | 70.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 910.00 | 910.00 | +0.0% | ▫️ |
| s100.render.frame.duration | 74.53 | 81.73 | +9.7% | ❌ |
| s100.render.instructions.processed.count | 78.00 | 78.00 | +0.0% | ▫️ |
| s100.symbol.cache.hit.count | 25.00 | 25.00 | +0.0% | ▫️ |
| s100.symbol.cache.miss.count | 11.00 | 11.00 | +0.0% | ▫️ |
| s100.symbol.resolve.duration | 0.03 | 0.03 | +22.1% | ❌ |
| s100.symbol.resolve.duration | 1.28 | 1.68 | +31.0% | ❌ |

## s101-render-warm

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 0.49 | 0.52 |
| Baseline MAD (ms) | 0.10 | — |
| Δ median | — | +6.1% |
| z (Δ/MAD) | — | +0.31 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.cell.pattern_clip | 0.13 | 0.11 | -19.0% | ✅ |
| s100.cell.portray | 369.50 | 365.23 | -1.2% | ▫️ |
| s100.cell.scene_build | 490.23 | 443.37 | -9.6% | ▫️ |
| s100.lua.execute | 358.28 | 354.87 | -1.0% | ▫️ |
| s100.lua.rule.invoke | 198.29 | 182.41 | -8.0% | ▫️ |
| s100.pipeline.vector.execute_rules | 360.52 | 356.52 | -1.1% | ▫️ |
| s100.pipeline.vector.stage.lua | 358.77 | 355.17 | -1.0% | ▫️ |
| s100.pipeline.vector.stage.rule_select | 0.49 | 0.49 | +0.7% | ▫️ |
| s100.pipeline.vector.stage.sort | 0.41 | 0.15 | -63.6% | ✅ |
| s100.pipeline.vector.stage.viewing_groups | 0.78 | 0.73 | -6.3% | ▫️ |
| s100.render.frame | 479.92 | 429.81 | -10.4% | ✅ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.lua.execute.duration | 69.79 | 68.13 | -2.4% | ▫️ |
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
| s100.lua.rule.invoke.duration | 36.34 | 38.05 | +4.7% | ▫️ |
| s100.lua.rule.invoke.duration | 0.62 | 0.59 | -4.3% | ▫️ |
| s100.lua.source.cache.hit.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.pattern.cache.miss.count | 2.00 | 2.00 | +0.0% | ▫️ |
| s100.pipeline.features.in | 12.00 | 12.00 | +0.0% | ▫️ |
| s100.pipeline.stage.duration | 70.05 | 68.16 | -2.7% | ▫️ |
| s100.pipeline.stage.duration | 0.07 | 0.07 | -1.2% | ▫️ |
| s100.pipeline.stage.duration | 0.21 | 0.02 | -88.6% | ✅ |
| s100.pipeline.stage.duration | 0.12 | 0.12 | +2.3% | ▫️ |
| s100.pipeline.stage.instructions.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 273.00 | 273.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 14.00 | 14.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 217.00 | 217.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 91.00 | 91.00 | +0.0% | ▫️ |
| s100.render.frame.duration | 84.89 | 85.52 | +0.7% | ▫️ |
| s100.render.instructions.processed.count | 39.00 | 39.00 | +0.0% | ▫️ |
| s100.symbol.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.symbol.cache.miss.count | 11.00 | 11.00 | +0.0% | ▫️ |
| s100.symbol.resolve.duration | 0.01 | 0.01 | +23.6% | ❌ |
| s100.symbol.resolve.duration | 1.84 | 1.75 | -4.9% | ▫️ |

## s102-coverage

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 1.35 | 1.30 |
| Baseline MAD (ms) | 0.22 | — |
| Δ median | — | -3.5% |
| z (Δ/MAD) | — | -0.21 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.coverage.pyramid.build | 5.80 | 5.66 | -2.5% | ▫️ |
| s100.dataset.open | 339.88 | 391.98 | +15.3% | ❌ |
| s100.hdf5.dataset.read | 160.93 | 186.10 | +15.6% | ❌ |
| s100.hdf5.file.open | 99.60 | 114.97 | +15.4% | ❌ |
| s100.hdf5.open | 35.11 | 49.91 | +42.2% | ❌ |
| s100.pipeline.coverage.process | 47.98 | 55.64 | +16.0% | ❌ |
| s100.pipeline.coverage.stage.read | 9.02 | 10.99 | +21.8% | ❌ |
| s100.pipeline.coverage.stage.resolve | 33.70 | 33.62 | -0.2% | ▫️ |
| s100.render.coverage.build | 42.57 | 42.39 | -0.4% | ▫️ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 4557.00 | 4557.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 0.00 | 0.00 | N/A | ▫️ |
| s100.coverage.pyramid.build.duration | 1.24 | 0.94 | -24.3% | ✅ |
| s100.hdf5.read.bytes | 5208.00 | 5208.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 31.99 | 33.36 | +4.3% | ▫️ |
| s100.hdf5.read.duration | 34.30 | 34.75 | +1.3% | ▫️ |
| s100.hdf5.read.duration | 7.56 | 8.18 | +8.2% | ❌ |
| s100.pipeline.duration | 9.33 | 10.58 | +13.3% | ❌ |
| s100.pipeline.stage.duration | 1.40 | 1.84 | +32.0% | ❌ |
| s100.pipeline.stage.duration | 6.55 | 7.06 | +7.8% | ❌ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |

## s102-coverage-open

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 1.42 | 1.30 |
| Baseline MAD (ms) | 0.21 | — |
| Δ median | — | -8.5% |
| z (Δ/MAD) | — | -0.59 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.dataset.open | 46.78 | 68.44 | +46.3% | ❌ |
| s100.hdf5.dataset.read | 9.31 | 21.38 | +129.6% | ❌ |
| s100.hdf5.file.open | 12.25 | 18.05 | +47.4% | ❌ |
| s100.hdf5.open | 2.89 | 12.05 | +316.8% | ❌ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.hdf5.read.bytes | 36456.00 | 36456.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 4.74 | 3.60 | -24.0% | ✅ |
| s100.hdf5.read.duration | 2.14 | 1.70 | -20.8% | ✅ |
| s100.hdf5.read.duration | 0.56 | 0.45 | -19.5% | ✅ |

## s102-coverage-render-large

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 156.11 | 114.75 |
| Baseline MAD (ms) | 21.40 | — |
| Δ median | — | -26.5% |
| z (Δ/MAD) | — | -1.93 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.coverage.pyramid.build | 237.99 | 216.56 | -9.0% | ▫️ |
| s100.dataset.open | 179.17 | 150.48 | -16.0% | ✅ |
| s100.hdf5.dataset.read | 30.26 | 53.74 | +77.6% | ❌ |
| s100.hdf5.file.open | 27.66 | 16.13 | -41.7% | ✅ |
| s100.hdf5.open | 16.94 | 5.95 | -64.9% | ✅ |
| s100.pipeline.coverage.process | 546.42 | 403.37 | -26.2% | ✅ |
| s100.pipeline.coverage.stage.read | 501.44 | 369.02 | -26.4% | ✅ |
| s100.pipeline.coverage.stage.resolve | 38.37 | 27.96 | -27.1% | ✅ |
| s100.render.coverage.build | 4944.49 | 4093.87 | -17.2% | ✅ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 7000000.00 | 7000000.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 0.00 | 0.00 | N/A | ▫️ |
| s100.coverage.pyramid.build.duration | 30.76 | 39.52 | +28.5% | ❌ |
| s100.hdf5.read.bytes | 8000000.00 | 8000000.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 0.25 | 0.22 | -13.0% | ✅ |
| s100.hdf5.read.duration | 6.05 | 6.06 | +0.2% | ▫️ |
| s100.hdf5.read.duration | 3.37 | 1.04 | -69.1% | ✅ |
| s100.pipeline.duration | 90.26 | 77.42 | -14.2% | ✅ |
| s100.pipeline.stage.duration | 83.27 | 69.95 | -16.0% | ✅ |
| s100.pipeline.stage.duration | 5.39 | 5.74 | +6.5% | ❌ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |

## s102-coverage-render-repeat

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 933.92 | 876.44 |
| Baseline MAD (ms) | 83.10 | — |
| Δ median | — | -6.2% |
| z (Δ/MAD) | — | -0.69 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.coverage.pyramid.build | 240.76 | 217.60 | -9.6% | ▫️ |
| s100.dataset.open | 92.75 | 87.43 | -5.7% | ▫️ |
| s100.hdf5.dataset.read | 24.81 | 28.61 | +15.3% | ❌ |
| s100.hdf5.file.open | 1.42 | 1.45 | +2.3% | ▫️ |
| s100.hdf5.open | 2.07 | 2.83 | +36.6% | ❌ |
| s100.pipeline.coverage.process | 4578.64 | 3782.47 | -17.4% | ✅ |
| s100.pipeline.coverage.stage.read | 4228.91 | 3529.82 | -16.5% | ✅ |
| s100.pipeline.coverage.stage.resolve | 274.96 | 209.15 | -23.9% | ✅ |
| s100.render.coverage.build | 37175.09 | 32632.01 | -12.2% | ✅ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 70000000.00 | 70000000.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 0.00 | 0.00 | N/A | ▫️ |
| s100.coverage.pyramid.build.duration | 38.05 | 35.55 | -6.6% | ▫️ |
| s100.hdf5.read.bytes | 8000000.00 | 8000000.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 0.35 | 0.31 | -9.5% | ▫️ |
| s100.hdf5.read.duration | 5.38 | 4.16 | -22.8% | ✅ |
| s100.hdf5.read.duration | 0.41 | 0.47 | +13.1% | ❌ |
| s100.pipeline.duration | 713.07 | 662.27 | -7.1% | ▫️ |
| s100.pipeline.stage.duration | 658.17 | 620.84 | -5.7% | ▫️ |
| s100.pipeline.stage.duration | 44.77 | 31.41 | -29.8% | ✅ |
| s100.portrayal.cache.hit.count | 70.00 | 70.00 | +0.0% | ▫️ |

## s102-coverage-viewport-fit

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 105.00 | 89.49 |
| Baseline MAD (ms) | 12.78 | — |
| Δ median | — | -14.8% |
| z (Δ/MAD) | — | -1.21 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.coverage.pyramid.build | 204.69 | 183.04 | -10.6% | ✅ |
| s100.dataset.open | 57.80 | 66.52 | +15.1% | ❌ |
| s100.hdf5.dataset.read | 13.93 | 23.79 | +70.8% | ❌ |
| s100.hdf5.file.open | 1.31 | 1.28 | -2.2% | ▫️ |
| s100.hdf5.open | 2.63 | 2.22 | -15.8% | ✅ |
| s100.pipeline.coverage.process | 456.50 | 374.08 | -18.1% | ✅ |
| s100.pipeline.coverage.stage.read | 425.76 | 360.88 | -15.2% | ✅ |
| s100.pipeline.coverage.stage.resolve | 14.99 | 9.91 | -33.9% | ✅ |
| s100.render.coverage.build | 3627.09 | 3002.05 | -17.2% | ✅ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 7000000.00 | 7000000.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 0.00 | 0.00 | N/A | ▫️ |
| s100.coverage.pyramid.build.duration | 35.00 | 26.98 | -22.9% | ✅ |
| s100.hdf5.read.bytes | 8000000.00 | 8000000.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 0.28 | 0.31 | +10.2% | ❌ |
| s100.hdf5.read.duration | 2.86 | 2.38 | -16.9% | ✅ |
| s100.hdf5.read.duration | 0.65 | 0.38 | -40.6% | ✅ |
| s100.pipeline.duration | 69.87 | 60.26 | -13.8% | ✅ |
| s100.pipeline.stage.duration | 66.15 | 57.54 | -13.0% | ✅ |
| s100.pipeline.stage.duration | 3.01 | 1.86 | -38.1% | ✅ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |

## s102-coverage-viewport-zoomed-in

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 1.27 | 1.22 |
| Baseline MAD (ms) | 0.15 | — |
| Δ median | — | -4.7% |
| z (Δ/MAD) | — | -0.39 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.coverage.pyramid.build | 31.17 | 40.31 | +29.3% | ❌ |
| s100.dataset.open | 65.70 | 87.08 | +32.5% | ❌ |
| s100.hdf5.dataset.read | 19.78 | 38.37 | +94.0% | ❌ |
| s100.hdf5.file.open | 0.85 | 0.81 | -4.9% | ▫️ |
| s100.hdf5.open | 5.97 | 1.67 | -72.0% | ✅ |
| s100.pipeline.coverage.process | 14.20 | 12.74 | -10.3% | ✅ |
| s100.pipeline.coverage.stage.read | 4.09 | 3.49 | -14.7% | ✅ |
| s100.pipeline.coverage.stage.resolve | 7.91 | 7.63 | -3.5% | ▫️ |
| s100.render.coverage.build | 37.52 | 48.96 | +30.5% | ❌ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 70000.00 | 70000.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 0.00 | 0.00 | N/A | ▫️ |
| s100.coverage.pyramid.build.duration | 5.64 | 7.45 | +32.1% | ❌ |
| s100.hdf5.read.bytes | 8000000.00 | 8000000.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 0.17 | 0.17 | +4.7% | ▫️ |
| s100.hdf5.read.duration | 4.46 | 2.52 | -43.6% | ✅ |
| s100.hdf5.read.duration | 0.42 | 0.26 | -39.3% | ✅ |
| s100.pipeline.duration | 2.69 | 2.24 | -16.5% | ✅ |
| s100.pipeline.stage.duration | 0.64 | 0.60 | -7.2% | ▫️ |
| s100.pipeline.stage.duration | 1.38 | 1.33 | -3.3% | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |

## s102-coverage-viewport-zoomed-out

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 6.43 | 5.54 |
| Baseline MAD (ms) | 1.11 | — |
| Δ median | — | -13.7% |
| z (Δ/MAD) | — | -0.80 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.coverage.pyramid.build | 47.49 | 47.08 | -0.9% | ▫️ |
| s100.dataset.open | 106.27 | 95.82 | -9.8% | ▫️ |
| s100.hdf5.dataset.read | 42.59 | 22.14 | -48.0% | ✅ |
| s100.hdf5.file.open | 0.88 | 0.84 | -4.9% | ▫️ |
| s100.hdf5.open | 1.71 | 1.61 | -5.9% | ▫️ |
| s100.pipeline.coverage.process | 78.17 | 64.25 | -17.8% | ✅ |
| s100.pipeline.coverage.stage.read | 68.77 | 53.49 | -22.2% | ✅ |
| s100.pipeline.coverage.stage.resolve | 7.71 | 8.66 | +12.3% | ❌ |
| s100.render.coverage.build | 219.54 | 181.36 | -17.4% | ✅ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 437500.00 | 437500.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 14.00 | 14.00 | +0.0% | ▫️ |
| s100.coverage.pyramid.build.duration | 6.25 | 6.77 | +8.4% | ❌ |
| s100.hdf5.read.bytes | 8000000.00 | 8000000.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 0.31 | 0.16 | -47.5% | ✅ |
| s100.hdf5.read.duration | 4.45 | 2.51 | -43.5% | ✅ |
| s100.hdf5.read.duration | 0.44 | 0.25 | -41.8% | ✅ |
| s100.pipeline.duration | 12.20 | 10.78 | -11.6% | ✅ |
| s100.pipeline.stage.duration | 10.26 | 8.98 | -12.4% | ✅ |
| s100.pipeline.stage.duration | 1.44 | 1.30 | -9.5% | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |

## s102-real-warm

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 5 | 5 |
| Median (ms) | 0.04 | 0.03 |
| Baseline MAD (ms) | 0.01 | — |
| Δ median | — | -19.5% |
| z (Δ/MAD) | — | -0.59 |

## s111-arrow-repeat

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 15.09 | 16.00 |
| Baseline MAD (ms) | 1.63 | — |
| Δ median | — | +6.0% |
| z (Δ/MAD) | — | +0.56 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.dataset.open | 128.68 | 122.16 | -5.1% | ▫️ |
| s100.hdf5.dataset.read | 55.95 | 54.32 | -2.9% | ▫️ |
| s100.hdf5.file.open | 7.56 | 7.92 | +4.8% | ▫️ |
| s100.hdf5.open | 1.69 | 1.71 | +1.1% | ▫️ |
| s100.pipeline.coverage.process | 127.82 | 149.76 | +17.2% | ❌ |
| s100.pipeline.coverage.stage.read | 109.56 | 128.67 | +17.4% | ❌ |
| s100.pipeline.coverage.stage.resolve | 6.45 | 6.15 | -4.6% | ▫️ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.coverage.cells | 196630.00 | 196630.00 | +0.0% | ▫️ |
| s100.coverage.overview.level_selected | 0.00 | 0.00 | N/A | ▫️ |
| s100.hdf5.read.bytes | 22472.00 | 22472.00 | +0.0% | ▫️ |
| s100.hdf5.read.duration | 7.76 | 7.19 | -7.3% | ▫️ |
| s100.hdf5.read.duration | 8.85 | 8.80 | -0.5% | ▫️ |
| s100.hdf5.read.duration | 0.37 | 0.33 | -10.7% | ✅ |
| s100.pipeline.duration | 21.13 | 20.38 | -3.6% | ▫️ |
| s100.pipeline.stage.duration | 17.01 | 16.44 | -3.4% | ▫️ |
| s100.pipeline.stage.duration | 1.06 | 0.92 | -13.4% | ✅ |
| s100.portrayal.cache.hit.count | 70.00 | 70.00 | +0.0% | ▫️ |

## s111-real-warm

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 5 | 5 |
| Median (ms) | 0.04 | 0.03 |
| Baseline MAD (ms) | 0.01 | — |
| Δ median | — | -15.8% |
| z (Δ/MAD) | — | -0.79 |

## s124-vector

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 0.53 | 0.52 |
| Baseline MAD (ms) | 0.06 | — |
| Δ median | — | -1.8% |
| z (Δ/MAD) | — | -0.15 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.cell.portray | 624.52 | 533.80 | -14.5% | ✅ |
| s100.cell.scene_build | 19.42 | 10.01 | -48.5% | ✅ |
| s100.dataset.open | 82.34 | 54.48 | -33.8% | ✅ |
| s100.featurecatalogue.parse | 53.36 | 49.12 | -7.9% | ▫️ |
| s100.pipeline.vector.process | 437.63 | 380.88 | -13.0% | ✅ |
| s100.pipeline.vector.stage.assemble | 12.66 | 8.59 | -32.1% | ✅ |
| s100.pipeline.vector.stage.feature_xml | 20.50 | 16.26 | -20.7% | ✅ |
| s100.pipeline.vector.stage.rule_select | 13.97 | 5.64 | -59.6% | ✅ |
| s100.pipeline.vector.stage.sort | 0.33 | 0.32 | -4.0% | ▫️ |
| s100.pipeline.vector.stage.viewing_groups | 0.48 | 0.66 | +39.3% | ❌ |
| s100.pipeline.vector.stage.xslt | 387.92 | 347.17 | -10.5% | ✅ |
| s100.render.frame | 2.29 | 2.15 | -5.9% | ▫️ |
| s100.xslt.compile | 274.14 | 230.34 | -16.0% | ✅ |
| s100.xslt.transform | 78.79 | 90.39 | +14.7% | ❌ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.pipeline.drawinginstructions.out | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.pipeline.duration | 69.30 | 54.14 | -21.9% | ✅ |
| s100.pipeline.features.in | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.pipeline.stage.duration | 1.99 | 1.35 | -32.3% | ✅ |
| s100.pipeline.stage.duration | 2.88 | 2.63 | -9.0% | ▫️ |
| s100.pipeline.stage.duration | 1.14 | 0.88 | -22.8% | ✅ |
| s100.pipeline.stage.duration | 0.05 | 0.04 | -19.1% | ✅ |
| s100.pipeline.stage.duration | 0.10 | 0.08 | -14.7% | ✅ |
| s100.pipeline.stage.duration | 62.63 | 48.60 | -22.4% | ✅ |
| s100.pipeline.stage.instructions.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.pipeline.stage.instructions.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 6.00 | 6.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 6.00 | 6.00 | +0.0% | ▫️ |
| s100.portrayal.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.portrayal.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.render.frame.duration | 0.40 | 0.30 | -25.9% | ✅ |
| s100.render.instructions.processed.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.symbol.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.symbol.resolve.duration | 0.32 | 0.23 | -27.7% | ✅ |
| s100.xslt.transform.duration | 16.41 | 12.66 | -22.9% | ✅ |

## s201-vector

### Iteration statistics

| Stat | Baseline | Candidate |
|------|----------|-----------|
| Samples | 20 | 20 |
| Median (ms) | 0.37 | 0.50 |
| Baseline MAD (ms) | 0.04 | — |
| Δ median | — | +35.4% |
| z (Δ/MAD) | — | +3.43 |

### Spans (sum of all iterations)

| Span | Baseline (ms) | Candidate (ms) | Delta | Status |
|------|--------------|----------------|-------|--------|
| s100.cell.portray | 865.51 | 900.72 | +4.1% | ▫️ |
| s100.cell.scene_build | 4.62 | 5.59 | +20.9% | ❌ |
| s100.dataset.open | 35.43 | 33.24 | -6.2% | ▫️ |
| s100.featurecatalogue.parse | 163.22 | 125.68 | -23.0% | ✅ |
| s100.pipeline.vector.process | 826.21 | 867.29 | +5.0% | ▫️ |
| s100.pipeline.vector.stage.assemble | 0.14 | 0.19 | +33.5% | ❌ |
| s100.pipeline.vector.stage.feature_xml | 106.45 | 112.27 | +5.5% | ❌ |
| s100.pipeline.vector.stage.rule_select | 1.43 | 2.15 | +50.3% | ❌ |
| s100.pipeline.vector.stage.sort | 0.22 | 0.27 | +21.2% | ❌ |
| s100.pipeline.vector.stage.viewing_groups | 0.20 | 0.23 | +15.3% | ❌ |
| s100.pipeline.vector.stage.xslt | 715.99 | 749.76 | +4.7% | ▫️ |
| s100.render.frame | 0.44 | 0.61 | +38.9% | ❌ |
| s100.xslt.compile | 536.01 | 572.54 | +6.8% | ❌ |
| s100.xslt.transform | 176.87 | 173.81 | -1.7% | ▫️ |

### Metrics

| Metric | Baseline | Candidate | Delta | Status |
|--------|----------|-----------|-------|--------|
| s100.catalogue.match.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.featurecatalogue.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.pipeline.drawinginstructions.out | 0.00 | 0.00 | N/A | ▫️ |
| s100.pipeline.duration | 135.58 | 161.14 | +18.9% | ❌ |
| s100.pipeline.features.in | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.pipeline.stage.duration | 0.01 | 0.01 | +23.9% | ❌ |
| s100.pipeline.stage.duration | 17.00 | 20.98 | +23.5% | ❌ |
| s100.pipeline.stage.duration | 0.21 | 0.25 | +16.4% | ❌ |
| s100.pipeline.stage.duration | 0.03 | 0.04 | +25.4% | ❌ |
| s100.pipeline.stage.duration | 0.03 | 0.04 | +41.0% | ❌ |
| s100.pipeline.stage.duration | 117.93 | 139.42 | +18.2% | ❌ |
| s100.pipeline.stage.instructions.count | 0.00 | 0.00 | N/A | ▫️ |
| s100.pipeline.stage.instructions.count | 0.00 | 0.00 | N/A | ▫️ |
| s100.pipeline.stage.instructions.count | 0.00 | 0.00 | N/A | ▫️ |
| s100.portrayal.cache.hit.count | 7.00 | 7.00 | +0.0% | ▫️ |
| s100.portrayal.cache.hit.count | 6.00 | 6.00 | +0.0% | ▫️ |
| s100.portrayal.cache.miss.count | 1.00 | 1.00 | +0.0% | ▫️ |
| s100.render.frame.duration | 0.02 | 0.02 | +22.1% | ❌ |
| s100.render.instructions.processed.count | 0.00 | 0.00 | N/A | ▫️ |
| s100.xslt.transform.duration | 27.75 | 31.62 | +13.9% | ❌ |

---
*Generated by EncDotNet.S100.PerfReport gate command*
