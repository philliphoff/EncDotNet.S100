# Water level adjustment of vertical clearances — Design Note

> Status: **Built** (§5): the clearance datum, its relation to the water
> level, the period maximum, the Object information rows, the route check's
> bridge spans, and the adjusted clearance labels, ◆ marker, span alert and
> **DEPTHS** flyout line on the chart. The open questions were decided on 2026-12-08 (§6). It extends
> [Chart-wide water level adjustment](chart-wide-water-level-adjustment.md),
> which adjusts depths only, to the vertical clearances of overhead
> features. [Catalogue versions UX](catalogue-versions-ux.md) left this out
> of the S-101 2.1.0 work (§9, item 7).

The mocks for this note are in
`clearance-water-level-mock.html`, rendered
as:

1. [Chart](clearance-water-level-mock-1-chart.png): adjusted clearance labels
   with the ◆ marker, and a span that isn't adjusted.
2. [Object information](clearance-water-level-mock-2-pick.png): the
   charted value, datum, separation, water level and adjusted value of a span,
   and the not-adjusted case.
3. [Depth basis flyout](clearance-water-level-mock-3-flyout.png): the new
   **Clearances** line.
4. [Route check](clearance-water-level-mock-4-route-findings.png): spans
   judged at the ETA water level.

## 0. Problem

A vertical clearance is measured from a vertical datum up to the underside
of the overhead feature. When the water is above that datum, there's less
room under the feature than the chart says. When the water is below it,
there's more.

SoundCharts applies S-104 water level to depths on the chart, in the
**Depth** card and in the route check. It doesn't apply it to clearances
anywhere:

| Where | Code | What it uses |
|---|---|---|
| Chart labels (`clr 23.0`) | `PortrayClearances` in `S101AttributeSupport.lua` | The charted `verticalClearanceValue` |
| Chart `NavHazard` on spans | `SpanFixed.lua`, `SpanOpening.lua` (S-101 PC 2.1.0) | Charted `verticalClearanceFixed` / `verticalClearanceClosed` against `SafetyHeight` |
| Route check overhead findings | `ChartCheck.Hazards.cs`, `CatalogRouteChartSource.VerticalClearance` | The charted value against air draft + air gap |

A surge or a spring tide above the clearance datum can make the charted
value hide a hazard: a span charted at 24.0 m above Mean High Water Springs
(MHWS) has 23.3 m under it when the water stands 0.7 m above MHWS. With an
air draft and gap of 23.5 m, the span doesn't raise `NavHazard` at its
charted value, so the route check reports nothing when it should be Must
review.

The opposite case matters too. A ship that can only pass a bridge near low
water needs the clearance at its ETA, not the charted one.

## 1. Constraints

- **The clearance datum isn't the sounding datum.** S-101 depths refer to
  the sounding datum (a low-water datum such as LAT or MLLW). Clearances
  and heights refer to a vertical datum that the S-101 DCEG limits to mean
  sea level or higher, or a local datum (IHO ENCWG4 paper
  [Consistent Use of Vertical Reference Datums in ENCs](https://iho.int/uploads/user/Services%20and%20Standards/ENCWG/ENCWG4/ENCWG4_2019_5.11_EN_Consistent%20Use%20of%20Vertical%20Reference%20Datums%20in%20ENCs_V1.pdf)):
  usually MHWS, MHHW or HAT. S-104 heights refer to the dataset's own
  `verticalDatum`, which S-104 Ed 2.0.0 §5.2 requires to be consistent with
  the underlying S-101 and S-102 depths, so in practice it's the sounding
  datum. A water level can't be subtracted from a clearance without knowing
  how the two datums relate.
- **Where S-101 records the clearance datum** (FC 2.0.0 and 2.1.0, as
  bundled under `content/S101/`):

  | Edition | Clearance datum | Separation from the sounding datum |
  |---|---|---|
  | 2.1.0 | `datumDifferenceInformation.verticalDatum` (1..1) inside `verticalClearanceFixed`, `Closed`, `Open` and `Safe` | `datumDifferenceInformation.datumSeparationValue` (0..1, real), with an optional `stationName` |
  | 2.0.0 and earlier | `verticalDatum` on the feature (SpanFixed, SpanOpening, Conveyor, CableOverhead, PipelineOverhead, Tunnel, WindTurbine, StructureOverNavigableWater, Gate, Crane), removed from these features in 2.1.0 | None |
  | Both | The `VerticalDatumOfData` meta feature covering the feature (S-101 §5.1 note, DCEG 3.10) | None |

  The FC defines `datumDifferenceInformation` as "the numeric difference
  between this datum and the sounding datum" but doesn't give the sign of
  `datumSeparationValue` (§6, decision 1).
- **One rule everywhere.** The chart, Object information and the route
  check must give the same clearance for the same feature, time and water
  level, as the depth adjustment does (chart-wide note §1).
- **Never silent.** An adjusted clearance is marked as adjusted, and a
  clearance that couldn't be adjusted says why wherever a water level was
  available.
- **Upstream rules stay byte-identical.** The Lua rules read adjusted
  values through the host data provider, as the depth shift does
  (`S101VerticalShift`); no rule is patched.

## 2. Decision

### 2.1 Which attributes are adjusted

`verticalClearanceValue` inside each of `verticalClearanceFixed`,
`verticalClearanceClosed`, `verticalClearanceOpen` and
`verticalClearanceSafe`, on every feature type that binds them: SpanFixed,
SpanOpening, Gate, CableOverhead, PipelineOverhead, Conveyor, Tunnel,
WindTurbine, StructureOverNavigableWater and Crane. The set is read from the
feature catalogue in use, not hard-coded, so S-401 and later editions follow
it.

Not adjusted:

- `verticalClearanceUnlimited`, horizontal clearances and `verticalUncertainty`.
- Heights and elevations (`height`, light heights with their own
  `datumDifferenceInformation` in 2.1.0). They describe the object, not the
  room under it, and nothing in the portrayal or the route check compares
  them with the vessel.
- S-57 cells drawn through the S-101 translation, as for depths (chart-wide
  note §3.2); the flyout lists them as not adjusted.

### 2.2 Relating the clearance datum to the water level

Let `C` be the charted clearance above the clearance datum `Dc`, `h` the
S-104 water level above its datum `Dw`, `Ds` the sounding datum at the
feature (`SoundingDatumResolver`, built in phase 1 of the chart-wide note),
and `s` the height of `Dc` above `Ds` from `datumSeparationValue`. The
water level above the clearance datum is `h_c`, and the clearance at that
time is

```text
C' = C − h_c
```

`h_c` comes from the first row that applies:

| Datums | `h_c` | Example |
|---|---|---|
| `Dc` = `Dw` | `h` | Non-tidal waters with clearances and water level on the same local datum |
| `Dw` = `Ds`, `s` given | `h − s` | Clearance on MHWS, S-104 on LAT, MHWS 4.6 m above LAT: `C' = C + 4.6 − h` |
| `Dc` undeclared | not adjusted: `ClearanceDatumNotDeclared` | |
| `Dw` undeclared | not adjusted: `WaterLevelDatumNotDeclared` | |
| `Dw` ≠ `Dc`, and `Ds` undeclared or ≠ `Dw` | not adjusted: `WaterLevelDatumNotRelated` | |
| `Dw` = `Ds` ≠ `Dc`, no `s` | not adjusted: `SeparationNotGiven` | 2.0.0 span on MHWS with S-104 on LAT |
| `s` contradicts `Dc` (see below) | not adjusted: `SeparationInconsistent` | |

The statuses are `ClearanceAdjustmentStatus` values, with `NoWaterLevel`
and `PartlyOutsideWaterLevel` (§2.3) added by the caller.

`Dc` resolves in this order: the clearance complex's
`datumDifferenceInformation.verticalDatum`, then the feature's 2.0.0
`verticalDatum`, then the `VerticalDatumOfData` meta feature covering the
feature. Codes outside the S-100 vertical datum list count as undeclared,
as in `VerticalDatumCheck.Compare`.

`s` is used only when it comes from the same `datumDifferenceInformation`
that declared `Dc`. The proposed sign is positive when `Dc` is above `Ds`
(§6, decision 1). As a guard against the other convention, a negative `s`
with a `Dc` at or above mean sea level (codes 3, 16–21, 26, 28–30) is
treated as inconsistent and not applied.

**No "apply anyway" override for clearances.** The depth adjustment lets
the mariner apply water level when a datum isn't declared (chart-wide note
Q2), because the S-104 and depth datums are meant to match. Clearance and
water-level datums are meant to differ, so assuming they match would be
wrong in the normal case, and the error has no fixed direction: it
understates the clearance when `Dc` is above `Dw` and overstates it when
`Dc` is below. When the relation is unknown the clearance stays charted and
says so. The route check doesn't use a conservative bound in its place
either (§6, decision 2).

The relation is a pure function in `EncDotNet.S100.Navigation`, next to
`VerticalDatumCheck`:

```csharp
public static class ClearanceDatumCheck
{
    // The offset from the water level to h_c, or the reason none applies.
    public static ClearanceDatumRelation Relate(
        ClearanceDatum clearance,        // Dc and, if given, s
        int? soundingDatum,              // Ds
        int? waterLevelDatum);           // Dw
}
```

As built, `S101VerticalClearances` (Datasets.S101) reads each clearance
complex with its `datumDifferenceInformation` from the feature record, and
`S101ClearanceAdjustment.DatumOf` (Datasets.Pipelines) resolves `Dc` in the
order above, with the `VerticalDatumOfData` areas read by
`SoundingDatumResolver`.

### 2.3 Where and when the water level is read

- **Position.** An overhead feature is a curve or a surface. It gets the
  **highest** `h` over its geometry, rounded up to 0.1 m: more water means
  less clearance, so rounding up never overstates the room (the opposite of
  the depth rule, which takes the lowest `h` and rounds down). A feature
  that isn't wholly inside the water-level footprint isn't adjusted
  (`PartlyOutsideWaterLevel`); spans are short, and splitting a label is
  meaningless.
- **Chart at view time.** The same `IWaterLevelField` the depths use.
- **Chart over a period.** **Lowest over period** (chart-wide note phase 4)
  gives the least water for depths. For clearances the conservative value
  is the most water, so the field gains a period maximum
  (`WaterLevelPeriodMaximum`), and the period mode applies the minimum to
  depths and the maximum to clearances. The flyout states both. As built,
  `IDepthAdjustment.ClearanceWaterLevelAt` gives clearances their water
  level with its datum; `WaterLevelDepthAdjustment` takes the maximum as an
  optional `clearanceField`, and without one a period adjustment leaves
  clearances charted.
- **Route check.** The water level at the span at the leg's ETA, from the
  `RouteCheckSources.WaterLevel` source `ClearanceCheck` uses, under the
  shared time rule (leg ETA, then plan departure, then `settings.At`). A
  leg without an ETA isn't adjusted; phase 2 adds a status for it.

### 2.4 Uncertainty

Object information shows `σ = √(σ_vc² + σ₁₀₄²)`, where `σ_vc` is the
clearance's `verticalUncertainty.uncertaintyFixed` and `σ₁₀₄` the S-104
uncertainty, as §3.3 of the chart-wide note does for depths. It doesn't
change the comparison with Safety Height or air draft. The mariner's air
gap is the margin.

### 2.5 The SafetyHeight alert on the chart

With **Water level adjustment** on, the clearance features in the footprint
are re-portrayed by `S101DepthAdjustmentPortrayal` along with the depth
features. `S101VerticalShift` (formerly `S101DepthShift`) holds a depth
shift (`+h`) per feature and sounding and a clearance shift (`h_c`) per
feature and clearance complex.
`HostFeatureGetSimpleAttribute` subtracts the clearance shift from
`verticalClearanceValue` when the attribute path's innermost complex is one
of the four `verticalClearance*` attributes.

`SpanFixed` and `SpanOpening` then compare the adjusted clearance with the
Chart display Safety Height, so `AlertReference:NavHazard` follows the
water level: a span charted above Safety Height gains the alert when the
water rises, and one charted at or below it loses the alert when the water
falls far enough. The ◆ marker shows the alert depends on the time. Depth
alerts stay on the charted values for now (chart-wide note Q6,
[#1272](https://github.com/philliphoff/EncDotNet.S100/issues/1272)); spans
don't wait for it (§6, decision 3).

### 2.6 Route-check findings

`ChartCheck` keeps finding overhead features through the portrayal's
`NavHazard`, and adds a step for spans (SpanFixed and SpanOpening, the
features Safety Height applies to):

1. `CatalogRouteChartSource` returns spans in the corridor and near band
   with their `ClearanceDatum`, whether or not their portrayal alerts at
   charted values. Without this, a span charted above Safety Height that
   drops below it at the ETA would never reach the check.
2. For each span the check reads the water level at the leg's ETA and
   applies §2.2. The clearance it compares is `C'` when adjusted, else `C`.
3. Grouping, extending `docs/route-checks.md` *Bridge spans and air draft*:

   | Clearance compared | Group | Meta line |
   |---|---|---|
   | `C'` ≤ air draft + gap | **Must review** | `clearance 22.3 m at 18:40 (charted 23.0 m), below air draft + gap 23.5 m` |
   | `C` ≤ air draft + gap < `C'` | **Check** | `clearance 24.4 m at 14:20 (charted 23.0 m), clears air draft + gap 23.5 m only with this water level` |
   | Both above | No finding (as today under 2.1.0) | |
   | Not adjusted, `C` ≤ air draft + gap | **Must review** (as today) | today's line + ` · water level not applied: <reason>` |
   | Not adjusted, no charted clearance | **Check** (as today) | `clearance not charted` |

   The middle row keeps a span that only clears because of the tide in
   front of the mariner, since a later ETA changes the answer. The reason
   is shown only when a water level exists at the span; with no S-104
   loaded the line is today's.
4. `HazardDetails` gains `ChartedVerticalClearance`, `WaterLevel` (height,
   datum, source, time) and `ClearanceAdjustment` (the status from §2.2).
   `VerticalClearance` becomes the value compared. No finding code changes.
   `PublicApi.txt`, the MCP `check_route` output and `s100 route check
   --json` carry the new fields; `RouteFindingFormatter` writes the meta
   lines for all three hosts.
5. When the plan has an air draft, a water level in the corridor, and no
   leg speed, the findings show *Add a speed to check bridge spans at the
   water level at each ETA* above them, like *Add an air draft to check
   bridge spans*.

The chart check's cache is keyed on legs and depth settings. The span step
runs after the cached sweep and is keyed on the leg ETAs and the water-level
source, so changing the departure re-evaluates spans without re-sweeping the
chart.

### 2.7 How the UI shows it

| Surface | Change | Mock |
|---|---|---|
| Chart | The adjusted figure in the `clr` / `sf clr` label, followed by the ◆ marker adjusted soundings use (chart-wide note Q3). It's appended to the text instruction that carries the adjusted value, because the label is centred and a separate marker can't be placed after it. Not-adjusted labels are unchanged. | 1 |
| Object information | A **Water level adjustment** section under the clearance complex: water level with datum, time, source and uncertainty; water level above the clearance datum; adjusted clearance with combined uncertainty and the charted value. When not adjusted, one row with the reason. | 2 |
| Depth basis flyout | Under **Depths on the chart**, a **Clearances** line: how many clearances in view are adjusted, and the reasons for the rest. **Where water level is applied** names clearances. The **DEPTHS** pill keeps its states; a clearance that can't be adjusted doesn't change it. | 3 |
| Mariner Settings | No new control. `Settings_WaterLevelAdjustment_Help` adds "and vertical clearances" and "where their datum is related to the water level". | 3 (caption) |
| Route findings | Meta lines from §2.6 and the speed prompt. | 4 |

As built in phase 1, the Object information rows are written by
`S101DatasetProcessor` in English, like the depth adjustment's rows: the
water level with its datum and uncertainty, the water level above the
clearance datum when it differs, and the adjusted clearance with combined
uncertainty, or "Not adjusted:" and the reason from
`ClearanceAdjustmentText`. They don't name the S-104 dataset and time, which
the depth basis flyout already shows, unlike mock 2. They appear only while
**Water level adjustment** is on, for features in or across its footprint.

New `Strings.resx` keys follow the existing patterns
(`Status_DepthBasisPopup_Clearances*`, `Check_AddSpeedForSpans`, and one
string per `ClearanceAdjustment` reason, shared by the pick, the flyout and
the findings so they use the same words).

## 3. Alternatives rejected

- **Adjust with the depth rule (`+h`, lowest `h`, rounded down).** Wrong
  sign and wrong conservative direction.
- **Assume the clearance datum is the water-level datum when undeclared.**
  See §2.2: the error has no fixed direction.
- **Convert clearances to the sounding datum with a datum model** (VDatum,
  tidal datum grids). SoundCharts has none bundled, and the ENC is the
  authority for its own datum relation.
- **Patch `SpanFixed.lua` to subtract a `WaterLevel` context parameter.**
  It edits upstream rules, needs a parameter per feature, and leaves the
  labels charted.
- **Only change the route check.** Leaves the chart's label and NavHazard
  disagreeing with the finding for the same span and time.

## 4. Tests

- `ClearanceDatumCheck.Relate`: every row of the §2.2 table, both signs of
  `s`, the inconsistent-separation guard, and codes outside the S-100 list.
- `S101VerticalClearances` and `S101ClearanceAdjustment.DatumOf`: complex,
  then 2.0.0 feature attribute, then `VerticalDatumOfData` coverage, on
  synthetic 2.0.0 and 2.1.0 cells.
- The S-101 portrayal data view (`S101LuaPortrayal.CreateDataView`):
  `verticalClearanceValue` is shifted only inside the
  four complexes, and depth attributes keep `+h`; run on both Lua engines
  (`LuaEngineDifferentialTests`).
- Portrayal: a SpanFixed gains and loses `NavHazard` as `h` crosses Safety
  Height; the label carries ◆ only when adjusted; highest `h` rounded up.
- Route check: the five grouping rows of §2.6, no ETA, a span charted above
  Safety Height that drops below it at the ETA, and the cache re-evaluating
  spans when only the departure changes; the three hosts give the same codes,
  groups and details.
- Period mode: depths use the period minimum and clearances the maximum.

## 5. Phases

| Phase | Scope |
|---|---|
| 1 (built) | `S101VerticalClearances`, `ClearanceDatumCheck`, `WaterLevelPeriodMaximum`, `IDepthAdjustment.ClearanceWaterLevelAt`; Object information rows. No chart change. |
| 2 (built) | Route check (§2.6) with `docs/route-checks.md`, `docs/how-a-route-check-works.md`, the Navigation README and MCP/CLI output. |
| 3 (built) | Chart labels, ◆ marker and NavHazard (§2.5), the flyout line and the setting's help text. |

The route check comes before the chart because it's where a hidden hazard
has the most effect, and it needs no new viewer UI beyond the meta line.

## 6. Decisions

The open questions were decided on 2026-12-08, each as this note
recommended.

1. **Sign of `datumSeparationValue`.** The bundled FC 2.1.0 doesn't define
   it, and the 2.1.0 DCEG isn't in the repository. SoundCharts takes it as
   the height of the clearance datum above the sounding datum, which gives
   positive values for the usual high-water clearance datums, and refuses a
   negative separation for a datum at or above mean sea level
   (`SeparationInconsistent`, §2.2). Revisit if the DCEG says otherwise.
2. **No conservative bound without a separation.** When `Dc` is a declared
   high-water datum, `Dw` is the sounding datum and `s` is missing (all
   2.0.0 data), `C − max(h, 0)` is a lower bound on the real clearance. The
   route check doesn't use it: it would flag spans that are safe in
   practice. The charted rule stays, with the reason shown.
3. **Span alerts follow the adjusted clearance now**, in phase 3, without
   waiting for #1272.
4. **Opening spans.** `verticalClearanceOpen` is adjusted for the label
   only; `verticalClearanceClosed` drives the alert and the route check, as
   in the upstream rule.
