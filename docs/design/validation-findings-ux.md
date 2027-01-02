# Validation findings: UX decision note

> Status: **Proposed** (2026-12-06). Nothing here is built yet.
> Mock: `validation-findings-mock.html`. Builds on the Validation tab of the
> Datasets inspector, the Critical badge (#1828, [ENC validation
> checks](enc-validation-checks.md) §8) and the [Logs panel](logs-panel.md).

Findings move to a **Validation** tab in the bottom dock, where findings of the
same kind share one row. The Datasets inspector loses its Validation tab and
gains one line that links to the dock. The dataset row keeps the only badge,
which counts one severity.

## 1. Problem

| # | Observation | Where |
|---|---|---|
| P1 | US1GLBDD shows 101 on its row (Critical only) and 104 on the Validation tab (everything), in the same colour. | `DatasetsView.axaml`, `ValidationCriticalCount` and `ValidationFindingCount` |
| P2 | The list is flat, in rule order, with no filter. It isn't virtualised. | `ItemsControl` in a `StackPanel` |
| P3 | Messages are cut off in a 320 px panel. The feature id is in the message and again on the next line. | finding row template |
| P4 | Findings with no location look disabled. Each row is a `Button` with `IsEnabled="{Binding HasSpatialLocation}"`. | finding row template |
| P5 | The most common finding never has a location. S58-507 doesn't pass one, though `S58Rules.Content.cs` has an `At(doc, cell, feature)` helper. | `S58Rules.MandatoryAttributes` |
| P6 | "Validation rules not yet defined for S-57." can show for a dataset that isn't loaded, is still being checked, or whose check failed. All three leave `Validation` null, as a missing rule pack does. | `ValidationEmptyStateMessage`, `DatasetLoaderService.SafeValidate` |

`s100 validate` on 25 NOAA cells (US1GLBDD and 24 Washington-area cells) shows
why grouping matters more than filtering:

| | 25 cells | US1GLBDD | Largest cell (US5WA40M) |
|---|---|---|---|
| Findings | 2,931 | 104 | 746 |
| Distinct rules | 14 | 4 | 5 |
| S58-507, missing mandatory attribute | 2,554 | 101 | 681 |
| Rows when grouped by rule, with S58-507 split by class and attribute | at most 11 per cell | 8 | 8 |
| Findings with a location | 325 | 3 | 65 |

Those S58-507 findings were all false, and
[#1986](https://github.com/philliphoff/EncDotNet.S100/pull/1986) removed them.
The same 25 cells now have 377 findings (29 Error, 348 Warning, none Critical)
from 13 rules, 344 of them with a location; US1GLBDD has 3 and the largest cell,
US5WA45M, has 67. Grouping still pays: 66 of those 67 are S58-40. The examples
below and the mock keep the earlier S58-507 counts, which a cell that really
lacks mandatory attributes would show.

## 2. The three questions

- **Move findings to a separate panel?** Yes, to the bottom dock (D1).
- **Filter types in and out?** Yes, by severity, rule, object class, attribute
  and text (D7, D8). Filters come second to grouping, because a cell has
  about ten kinds of finding at most in the sample.
- **Collapse findings of the same kind?** Yes, always, with the groups
  collapsed at first (D4).

## 3. Decisions

### Place and scope

**D1. A Validation tab in the bottom dock**, between Clearance and Logs. The
dock is as wide as the map, so a typical 90-character message fits on one line
(with the details pane open the row trims, and the pane has the full text). The
map stays visible above it. It reuses `AddActivityTab`, `DockTabStrip` and the
Logs layout: toolbar, list, resizable details pane. The tab is called
*Validation* because *Findings* already means route findings. It never opens
by itself and has no tab badge, since dock badges count what's new.

Rejected: wrapping messages in the left panel (50 near-identical findings
become 150 lines); the right dock (360 px, and it would hide Object
information, which you want beside a finding); a window or dialog (§8 of the
checks note rules out dialogs, and it would cover the map).

**D2. The tab follows the selected dataset**, as the inspector and the map
markers do. Its toolbar names the dataset. Changing the selection keeps the
filters and which groups are open, and clears the selected finding. A later
slice adds a scope choice, *Selected dataset* or *All open datasets*. With *All*, the list
gains a Dataset column, selecting a finding selects its dataset, and a line
says how many datasets have been checked, because cells that haven't loaded
have no findings yet. *All* isn't the default: selecting a cell asks about that
cell, and its markers are the ones on the map.

### Counts

**D3. A badge is a severity glyph and that severity's count.** Badges never add
severities together. Totals appear only in text, with their breakdown.

| Place | Shows | US1GLBDD |
|---|---|---|
| Dataset row, in both the Datasets list and the Exchange sets tree | Critical count, or the Error count when nothing is Critical; hidden when there are neither | Critical 101 |
| Dock severity toggles | One count per severity present, and Expected | Critical 101, Warning 3 |
| Validation line in the inspector (D14) | The parts that aren't zero, in words | 101 critical, 3 warnings |

The row badge used to be Critical only (checks note §8). Most GML and HDF5 rules
stop at Error, so a failing S-124 dataset showed nothing on its row.

Filters never change a badge or a toggle's count. Warning, Info and expected
findings don't get a badge: they don't make a dataset fail, and a clean
converted cell shouldn't look faulty.

Rejected: a total on the badge. 104 in the Critical colour says there are 104
critical findings.

### Groups

**D4. One row per kind.** The key is the rule id, severity, expected-by clause,
object class and attribute. US1GLBDD becomes eight rows: LNDRGN without CATLND
(50), SEAARE without CATSEA (35), SBDARE without NATQUA (14), and five single
findings. Class and attribute are new fields on the finding (§6). A rule sets
them when they change what has to be fixed. A rule that doesn't set them
groups by rule id.

- Groups start collapsed. If there's only one, it starts open.
- A **group of one** is the finding itself: its message, no chevron, no count.
- Order: Critical, Error, Warning, Info, then expected. Within each, largest
  group first, then rule id.

Rejected: grouping by rule alone (101 of US1GLBDD's 104 findings would be one
row); two levels, rule then class (an extra click, for a split only a few rules
need); Routes' "merge all but Must review" rule (here Critical findings are the
ones that repeat).

**D5. The group title is the rule's own description**, then the class and
attribute, then the rule id and the count: *Mandatory attributes must be
present · LNDRGN · CATLND · S58-507 · 50*. `IValidationRule.Description`
exists, but the report drops it, and in the S-58 pack it's only a citation
(§6). We write the descriptions ourselves; IHO text can't be shipped (checks
note §4.2). A rule with no description, such as a host's own, shows its first finding's
message after "For example:"; every rule in the libraries has one. In another
language the title is translated (`RuleTitles`), the rule id isn't, the details
also give the English title, and search finds all three. A finding's message is
translated the same way (`FindingMessages`), with its values as they are.

**D6. Expected and Info findings are listed, last.** Expected groups keep the
grey icon and say which clause expects them. Neither is filtered out by
default: a new user wouldn't know the filter was on.

### Filters

**D7. Severity toggles.** Critical, Error, Warning, Info and Expected, each with
its glyph and count, all on at first. Turning one off hides those rows. A
toggle with nothing to show is hidden. These differ from the Logs chips, which
pick one level, because here the user wants to hide one and keep the rest.

**D8. Search tokens for everything else**, as in Logs: plain text, plus
`rule:S58-507`, `class:LNDRGN`, `attribute:CATLND`, each with a `-` form that
hides. The row menu writes them (*Show only S58-507*, *Hide S58-507*, *Hide
LNDRGN*), so nobody has to learn the syntax, and the filter stays visible and
editable. Rejected: a checklist of rules, since the S-58 pack alone has over 500.

**D9. An active filter is always visible.** While anything is hidden, a line
under the toolbar says "Showing 7 of 8 kinds, 90 of 104 findings" with **Clear
filters**. A group whose findings are partly hidden shows "3 of 14". Filters
last for the session and aren't saved.

### Selection, details and the map

**D10. Selecting isn't zooming.** A click or an arrow key selects a row, fills
the details pane and emphasises its marker. The map doesn't move, so you can
arrow through 50 findings without 50 jumps. Double-click, Enter or **Zoom to**
moves the map. A selected group offers **Zoom to all**. This departs from the
Routes findings list, where a click zooms: a route has an order to follow along,
and a cell's findings don't.

**D11. No location is a fact about a finding, not a disabled row.** Every row
has full ink and can be selected. Findings with a location have a pin at the
end of the row. The details say "This finding has no location." in place of
**Zoom to**. S58-507 and the other feature checks should pass the feature's
position, as the S-101 pack's `S158CheckRule.Finding` already does.

**D12. Markers follow the list.** The map draws the selected dataset's findings.
While the Validation tab is shown, it draws only those that pass the filters.
Closing the tab brings them all back, so no hidden filter affects the map. The
selected finding gets a larger marker; a selected group, all of its markers.

**D13. The details pane holds the long text**: severity and rule id, the rule's
description, the full message (wrapped and selectable), feature id, class,
attribute, position, source check and clause, and the expected-by clause. A row
in an open group leads with the feature id, then the message, muted and trimmed,
because the messages in a group are nearly the same. A finding with no feature
shows its message. Width and splitter are as in Logs D13.

### The Datasets panel

**D14. The inspector's Validation tab goes.** The dock follows the selected
dataset, so the tab would repeat it. The inspector's Dataset tab gets a
**Validation** line: "101 critical, 3 warnings · **Show findings**". It also
carries the other states in §4. The line is needed as well as the row badge,
because a dataset with only warnings has no badge.

Rejected: keeping the tab as a list of kinds. It would show the dock's own rows
beside the dock.

**D15. The row badge is a button.** It selects the dataset and opens the dock's
Validation tab. **View › Validation** opens it too. **T** and **View ›
Timeline** must still open the Timeline when the dock last showed Validation,
as they do for Logs (`ToggleTimelineCommand`).

**D16. Narrow windows.** Below 900 px the bottom dock is hidden, and the window
can't go below 800. In that range the Validation line still gives the counts,
and **Show findings** is disabled, with "Widen the window to see each finding."
The row badge only selects the dataset. A second findings list isn't worth
keeping for a 100 px range.

### Everything else

**D17. Keyboard and screen readers.** Up and Down move through rows. Right opens
a group; Left closes it, or goes from a finding to its group. Enter zooms.
Ctrl+F (⌘F) goes to the search, Ctrl+C (⌘C) copies the selection, and Esc clears the
selection, then the search. A group row is named "Critical, Mandatory
attributes must be present, LNDRGN CATLND, 50 findings" and exposes its open
state through `IExpandCollapseProvider`, which the `ui_*` tools already read.
The "Showing…" line is a polite live region. Severity is always a glyph and a
word or name, never colour alone. The Critical red `#750B1C` is only about
1.75:1 on the Night chrome's `#100404`, so glyphs need a lighter red in dark
themes.

**D18. Performance.** One virtualised `ListBox` shows a flat list of groups and
the findings of open groups. Finding rows are created when a group opens.
Grouping is one pass when the report arrives; filtering doesn't regroup.
`ValidationReport.Counts` recounts on every read, so the entry reads it once.
Target: 10,000 findings filter without a visible pause.

**D19. Copy and export.** Copy finding, Copy group and **Copy all** (what's
shown) give tab-separated text with a header row: severity, rule, class,
attribute, feature, latitude, longitude, message. A later **Export…** writes
the JSON that `s100 validate --format json` writes.

### Slice 3

**D20. A marker selects its finding.** A plain click on a finding's marker, or
inside its box, opens the Validation tab (when the window is wide enough) and
selects the finding there: its group opens and its row scrolls into view. The
map doesn't move (D10). When the tab's filters hide the finding, they are
cleared first, so the selection is never hidden. Clicking the same spot again
steps through the findings under it, markers nearest first, then boxes smallest
first, with the more severe first on a tie. In a narrow window the finding is
still selected, ready for when the tab opens. Pick Mode and the pick modifier
keep their meaning: only a plain click reaches the markers, and one that misses
them goes to the Library coverage as before.

**D21. Zoom to stops at the compilation scale.** Zooming to a point finding
went to about 1:7,800, past the cell's 1:25,000 and into overscale. **Zoom to**
and **Zoom to all** now fit the extent, then back out to the cell's compilation
scale when that is smaller, around the extent's centre. A cell with no known
scale zooms to the extent. **Zoom to** moves into the details pane's header, so
it stays in view in a short dock; the header's copy button, named after what it
copies, replaces the second copy button below the fields.

**D22. An MCP tool for the groups.** `get_validation_groups` returns a dataset's
findings grouped as the tab groups them, in the tab's order, with the rule's
description, the published check and counts, and optionally the findings. It
takes the tab's search syntax and a severity list, but leaves the tab, the
selection and the map alone: an agent summarising a cell shouldn't change what
the user is looking at. Without a dataset id it reads the selected dataset.

## 4. Layout

```
 TIMELINE   VALIDATION   LOGS                                              ×
 US1GLBDD  [⛨ 101] [⚠ 3]  [Filter by text, rule or class…]         Copy all
 Showing 7 of 8 kinds, 90 of 104 findings · Clear filters   (only if filtered)
──────────────────────────────────────────────────────┬─────────────────────
 ▾ ⛨ Mandatory attributes must be present              │ ⛨ Critical · S58-507
     LNDRGN · CATLND                    S58-507    50  │ Mandatory attributes…
     LNDRGN AGEN=550, FIDN=948747190… has no CATLND… ⌖ │ LNDRGN AGEN=550, …
     LNDRGN AGEN=550, FIDN=1071264985… has no CATL…  ⌖ │ Feature    AGEN=550…
 ▸ ⛨ Mandatory attributes must be present              │ Class      LNDRGN
     SEAARE · CATSEA                    S58-507    35  │ Attribute  CATLND
   ⚠ CTNARE AGEN=550… shares an edge…   S58-1806     ⌖ │ [Zoom to] [Copy]
```

Title and class share one line when the dock is wide enough. The details pane
shows only while something is selected.

### States

| State | Dock and Validation line text |
|---|---|
| Nothing selected, or a source or live feed is selected | Select a dataset to see its findings. |
| Not loaded (loading, or a deferred cell) | Not checked yet. {0} is checked when it loads. |
| Checking | Checking {0}… |
| Check failed | {0} couldn't be checked. See Logs for details. |
| No rule pack | SoundCharts has no validation rules for {0}. *(product)* |
| No findings | No findings. {0} rules checked. |
| Filtered to nothing | No findings match the filters. **Clear filters** |

## 5. Strings

New keys use `Validation_*`, with `Tooltip_Validation*` and
`Label_Validation*` for tooltips and accessible names. Counts need singular and
plural forms.

| Key | Text |
|---|---|
| `Validation_Title`, `Menu_Validation` | Validation |
| `Validation_Count*Format` | {0} critical, {0} errors, {0} warnings, {0} info, {0} expected *(the parts that aren't zero, joined)* |
| `Validation_SearchWatermark` | Filter by text, rule or class… |
| `Validation_ShowingFormat` | Showing {0} of {1} kinds, {2} of {3} findings |
| `Validation_ClearFilters` | Clear filters |
| `Validation_GroupPartialFormat` | {0} of {1} |
| `Validation_ExampleFormat` | For example: {0} |
| `Validation_ShowFindings` | Show findings |
| `Validation_WidenWindow` | Widen the window to see each finding. |
| `Validation_ZoomTo` / `Validation_ZoomToAll` | Zoom to / Zoom to all |
| `Validation_NoLocation` | This finding has no location. |
| `Validation_GroupNoLocation` | None of these findings has a location. |
| `Validation_GroupSomeLocatedFormat` | {0} of {1} have a location. |
| `Validation_Menu_ShowOnlyFormat` / `Validation_Menu_HideFormat` | Show only {0} / Hide {0} |
| `Validation_CopyFinding` / `Validation_CopyGroup` / `Validation_CopyAll` | Copy finding / Copy group / Copy all |
| `Validation_Field_*` | Feature, Class, Attribute, Position, Check, Expected by |
| `Tooltip_ValidationRowBadge*` | {0} critical findings. / {0} error findings. *(then "Show them in Validation." once the dock exists)* |
| `Tooltip_ValidationSeverityToggle` | Show or hide {0} findings |
| `Label_ValidationGroupFormat` | {0}, {1}, {2}, {3} findings |

Rule descriptions and messages come from the libraries and are in English, as
messages are today.

## 6. Model changes

No text is parsed out of messages. Everything below is in
`src/EncDotNet.S100.Core/Validation/` unless it says otherwise.

| Change | Why |
|---|---|
| `ValidationFinding`: add `string? FeatureType` and `string? Attribute` (catalogue codes, such as `LNDRGN` and `CATLND`). | Group key, filters and details (D4, D8). Neither is available today: `RelatedFeatureId` is only the FOID. |
| `ValidationReport`: add `IReadOnlyList<ValidationRuleInfo> Rules` for the rules with findings. `ValidationRuleInfo` is a new record: `RuleId`, `Description`, `SourceCheck`. `ValidationRuleSet.Run` fills it. | The rules carry both, but the report keeps only counts (D5, D13). |
| Keep `Rules` wherever a report is rebuilt: `AxisOrderFindings.Append`, `S101ExchangeSetValidation`, `S58Rules.ExchangeSet.cs`, and the S-102, S-104 and S-111 processors. | Otherwise titles vanish for those products. |
| S-58 rules: write real descriptions. `S58Rules.Rule` sets "S-58 Ed 8.0.0 check 507 (…)", which repeats `SourceCheck`. Start with the 14 rules in the sample. | Group titles. The GML and HDF5 packs already have usable sentences. |
| S-101 rules: drop the "(S-158:101 Ed … check …)" suffix from descriptions. | It repeats `SourceCheck`. |
| S-58 `CheckRule`: add a `Finding(doc, feature, message)` overload that sets the id, class and location. Use it first in S58-507. | P5, D11. |
| `S100ValidationFinding` (`Renderers.Mapsui`): add a selected flag. | D12. |
| Viewer `DatasetEntry`: add a validation state (not loaded, checking, failed, no rules, ready), and make `SafeValidate` report failure apart from null. Extend `DatasetValidationState`, which `select_dataset` returns, to match. | P6. |

## 7. Slices

1. **Groundwork.**
   - 1a. `FeatureType`, `Attribute` and `Rules` in Core, filled first by the
     S-58 and S-101 attribute checks; descriptions for the 14 S-58 rules in the
     sample; the validation state (P6); the row badge (D3).
   - 1b. Location, class and attribute for S58-507 (P5), after #1986, which
     edits the same rule. Done with 1a.
2. **The Validation tab.** D1, D2 (selected dataset), D4 to D18, and copying.
   The same change adds the inspector's Validation line and removes its
   Validation tab, so no version has both or neither. Update the viewer README's
   *Validate datasets* section. Done: the tab follows the selected dataset;
   View › Validation, the row badge and the inspector's **Show findings** open
   it; `select_dataset` no longer takes `validation` as a tab.
3. **The map and agents.** D20 to D22: selecting a finding from its marker,
   **Zoom to** stopping at the compilation scale, and `get_validation_groups`.
4. **Later.** *All open datasets*, **Export…**, and opening the feature in
   Object information.

Out of scope: ignoring or suppressing findings permanently, fixing data,
turning rules on and off, running validation again on request, exchange-set
level checks, and grouping in `s100 validate` output.

## 8. Open questions

1. Can a cell's markers get too dense to read without clustering? US5WA31M,
   the busiest NOAA cell checked (401 findings), stays readable at 1:40,000, so
   wait for a cell that shows the problem.
2. Should a click zoom, as in Routes? Tried with US5WA31M: stepping through
   rows without the map moving reads better, so D10 stands.
3. Who writes the remaining S-58 descriptions, about 500? The XML comments on
   the rules are a starting point, and the "For example:" fallback covers the gap.
