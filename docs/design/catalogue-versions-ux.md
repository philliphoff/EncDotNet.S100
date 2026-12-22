# Catalogue versions — UX proposal

> Status: **Implemented** (#1897, #1904, #1918); open questions decided
> 2026-12-02, with the additions in §10.
> Mock: `catalogue-versions-mock.html` (PNG renders `catalogue-versions-mock-1-…`
> to `-8-…` alongside it). Builds on the Catalogues activity
> ([Catalogue panels](catalogue-panels.md), which left "more than one edition
> per product" as its Q1) and Settings → Chart display (#845).

SoundCharts will bundle more than one catalogue edition per product, starting
with S-101 2.0.0 and 2.1.0 (keep latest + previous). Each product gets one
viewer-wide **catalogue policy**: *Latest* (default; older charts are
converted forward), *Match chart edition* (falling back to Latest), or a
*pinned* version. This note decides where that choice lives, how every chart
says which edition drew it, and how the two new S-101 2.1.0 context
parameters, `SafetyHeight` and `PreferredLanguage`, are edited. It also adds an
air draft to the route check, which uses `SafetyHeight` to find bridge spans
the vessel can't pass under.

## 1. Goals and non-goals

Goals:

- One place to choose the edition per product, in the activity that already
  answers "which catalogues draw my chart" (catalogue-panels J2).
- Every S-101 chart says which edition drew it: Datasets row, dataset
  inspector, Object information.
- Converting forward reads as normal, not as a fault. Real loss (a newer chart
  on an older catalogue, an edition SoundCharts doesn't include) is said
  plainly, in the existing warning places.
- Products with one bundled edition look exactly as they do today.
- Safety Height and an ordered language list fit the Chart display page's
  existing patterns; the list is fully keyboard operable.
- A route's air draft is set next to its draft, and spans below it show as
  route-check findings.

Non-goals:

- Per-chart overrides (adjacent cells must draw alike).
- Choosing an edition in Chart reference: it follows the policy (D15).
- Mocking the `s100` CLI or MCP; §6 fixes the shared wording.
- Installing editions from exchange sets (catalogue-panels §6.6).
- Water level adjusting charted clearances (§9.7).
- A per-leg air draft override (§9.6).

## 2. Decisions

| # | Decision |
|---|---|
| D1 | The policy lives in the **Catalogues activity**, as an **Edition** group at the top of a product's details pane, above *Feature catalogue* and *Portrayal catalogue*. Not in Settings: catalogue-panels §3 dropped *Settings › Catalogues*, and the group sits next to the versions and sources it changes. Every existing **Catalogues…** link already opens the activity at the product. |
| D2 | The group is a `ComboBox` (`MinWidth` 220) with a one-line help that changes with the choice, then two fields: **Included** (bundled editions, newest first) and **In use** (how many loaded datasets each edition draws). Items: *Latest (2.1.0)*, *Match each chart's edition*, then under an *Always use* header one item per bundled version. Each item has a muted second line. |
| D3 | **Products with one bundled edition show no Edition group**, no tag and no edition in Datasets subtitles (frame 5). The group appears as soon as a second edition ships for that product. No disabled chooser with one item. |
| D4 | Latest is the default and gets no tag (catalogue-panels D4: tags only for non-defaults). Match gets the neutral tag **Matches charts**; a pinned version gets **Pinned**. Both count under the **Changed** pill. The row's catalogue line reads "Feature 2.0.0 · Portrayal 2.0.0" when pinned and "Matches each chart · 2.0.0, 2.1.0" under Match with mixed editions loaded. |
| D5 | Changing the policy applies live like any catalogue change (catalogue-panels D6): it raises `CataloguesChanged`, redraws the product's loaded datasets, and shows the existing toast with **Undo**. A pinned product's details get **Use latest** as a one-click way back. |
| D6 | A custom or command-line catalogue still wins for its kind (precedence CLI > custom > policy > bundled). `--catalogue-version` disables the chooser for the session, with the *Command line* tag and a help line naming the flag (frame 5). A custom catalogue of one kind leaves the chooser on; its help adds that the custom catalogue draws instead (`Catalogues_Edition_CustomNoteFormat`). |
| D7 | **Datasets row subtitle** gains the edition, only for multi-edition products: "S-101 · 2.1.0" when chart and catalogue match, "S-101 · 2.0.0 chart, drawn with 2.1.0" when they differ, "S-101 · drawn with 2.1.0" when the chart declares no edition. The tooltip (existing `SubtitleTooltip`) explains. Forward conversion is plain muted text. A chart drawn with an **older** catalogue than it was made for (pinned) uses the existing `attention` style: the library draws it as-is, with no backward conversion, so feature types new in its edition get the default symbol and values new in it aren't shown (§9.2). |
| D8 | An edition SoundCharts doesn't include (Match fallback, e.g. a 1.2.0 trial cell) already trips `SpecVersionAssessment.IsWarning`. Its existing warning line (`Datasets.Row.VersionWarning`, with **Catalogues…**) is reworded to also say which catalogue drew it. No second warning is added. A fallback that isn't a warning (no declared edition) stays muted in the subtitle. |
| D9 | **Dataset inspector**, Dataset tab: a new **Edition** field (the edition the dataset declares, from DSID) under *Spec*; the existing **Drawn with** line keeps "Feature 2.1.0 · Portrayal 2.1.0" and gains a muted second line when the chart was converted, with the number of dropped values when there are any. |
| D10 | **Object information**: the monospace identity caption appends "drawn with 2.1.0" for multi-edition products (and Copy identity includes it). A feature whose type was renamed by conversion gets one muted line under the caption: "This 2.0.0 chart encodes it as Swept Area." An attribute value that 2.1.0 no longer has is shown as a muted italic row, not silently dropped (frame 4). |
| D11 | **Safety Height** joins Mariner Settings after Deep Contour, same layout as the depth fields (term label over a `TextBox`, `MinWidth` 120, commit on lost focus, revert on invalid input). Stored in metres. Shown in metres when Depth Unit is Metres, otherwise in feet (fathoms make no sense for a height), the rule `WavesInMetres` already uses for wave limits. Visible help line, because unlike the depths it needs explaining. It drives the chart view only; route checks use the route's air draft (D16). It changes no symbol: in the 2.1.0 PC only the SpanFixed and SpanOpening rules read it, adding a navigation hazard alert (`AlertReference:NavHazard`) when a span's vertical clearance is missing or at or below it; cables and power lines don't use it. |
| D12 | **Preferred Languages** replaces **National Language**: an ordered list (a `ListBox`, max width 440) with numbered rows, per-row **Move up / Move down / Remove** icon buttons, and an **Add a language…** editable `ComboBox` plus **Add** below. The default list is one row, *System language: English (eng)*, which follows the OS culture as `""` does today, so upgrading changes nothing. The last row can't be removed. |
| D13 | Keyboard: the list takes the Datasets list's gestures, **Alt+Up / Alt+Down** to move, **Delete** to remove, plus **Enter** in the add box to add and keep focus there. The row buttons do the same for pointer users. |
| D14 | When the list holds more than one language, a muted note under it says that charts drawn with S-101 2.0.0, and S-401 charts, use only the first language, naming it. Codes are stored as ISO 639-2/T (`eng`, `fra`, `deu`), as S-100 Ed 5.2.1 and S-101 2.0.0 specify; /B codes typed in (`fre`, `ger`, `dut`, `chi`) are accepted as aliases and normalised to /T (§9.5). |
| D15 | **Chart reference follows the policy**: the pinned version when pinned, otherwise Latest (Match uses Latest too). Its product header names that edition as today. No separate edition picker. |
| D16 | **Air draft and Required air gap** are route check settings, added to the Passage card's **Your check settings** grid on the row under *Draft · squat* and *Required UKC*, with *Departure* moving down a row (frame 8). Same field boxes, units (`PassageQuantity.Depth`: metres, or feet when Depth Unit isn't metres), parsing (`PassageFormatting.TryParse`) and revert-on-invalid as Draft. Like Required UKC, an unset air gap checks against 0 and shows the *static* suffix once set. Route-level only for now; legs don't override it. They're local check settings, not route content, like Draft, so they aren't exported (unless the route file carries them, shown with *from file* like Draft). |
| D17 | The route check portrays with **Safety Height = air draft + air gap**, so with a 2.1.0 catalogue only SpanFixed and SpanOpening at or below it (or with no charted clearance) raise NavHazard and become `route_check.overhead_on_route` findings. They use the existing finding row, title ("Span fixed over the track") and *Route check* tag; the meta line adds the clearance. A span **below** air draft + gap goes under **MUST REVIEW** (octagon, like a depth below the UKC setting); a span with **no charted clearance** stays under **CHECK**. |
| D18 | **No air draft set**: the check portrays without a usable Safety Height, every span raises NavHazard (as every Bridge does under 2.0.0), and all are CHECK findings with their clearance in the meta line. A muted prompt above the findings, "Add an air draft to check bridge spans", mirrors the existing *Add a draft to check clearance*. Under a 2.0.0 pin the same applies: 2.0.0 has no SafetyHeight, so spans are listed to check, with the clearance shown, and the air draft isn't compared. *As built, the check compares the charted clearance itself, so this pin sentence doesn't hold: see §10.2.* |

## 3. States

| State | Frame | What shows |
|---|---|---|
| Default (Latest) | 1 | S-101 row has no tag. Edition: *Latest (2.1.0)*; In use "2.1.0 for 3 datasets, 1 converted from 2.0.0". Converted rows' subtitle "S-101 · 2.0.0 chart, drawn with 2.1.0", muted. |
| Pinned 2.0.0 | 2, 3 | Tag *Pinned*; summary "3 datasets loaded · pinned to 2.0.0"; versions 2.0.0; **Use latest**; toast "S-101 is now drawn with 2.0.0. 3 datasets redrawn." with **Undo**. A 2.1.0 chart's subtitle "S-101 · 2.1.0 chart, drawn with 2.0.0" in the attention colour. |
| Match, editions mixed | 3 | Tag *Matches charts*; row line "Matches each chart · 2.0.0, 2.1.0"; In use "2.1.0 for 3 datasets, 2 by fallback · 2.0.0 for 1". Each chart's subtitle shows its own edition. Help warns that neighbouring charts may look different. |
| Match, no declared edition | 3 | Subtitle "S-101 · drawn with 2.1.0", muted; tooltip explains. |
| Match, edition not included | 3 | Existing warning line, reworded (§5.2), with **Catalogues…**. |
| Single-version product | 5 | Today's details, no Edition group; subtitle "S-102". |
| Command line | 5 | Tag *Command line*; chooser disabled showing the flag's value; help names the flag. |
| Pin unavailable | 5 | After an update drops the pinned version: the saved pin is kept (the chooser still shows *Always 2.0.0*), amber tag *Pin unavailable*, amber help line, charts drawn with Latest until the user chooses again (§9.3). Counts under Problems and in the activity badge. |
| Custom catalogue of one kind | — | Chooser enabled; help appends `Catalogues_Edition_CustomNoteFormat`. The custom kind's group shows *Custom* as today. |
| Language list, default | 6 | One *System language* row; buttons disabled; no note. |
| Language list, edited | 7 | Numbered rows; selected row has a focus ring; note names the first language. |
| Add errors | 7 | Error line under the add box, red border, **Add** disabled: not an ISO 639-2 code; already in the list. |
| Air draft set | 8 | Spans below air draft + gap: MUST REVIEW, meta "clearance 18.0 m, below air draft + gap 23.5 m". No charted clearance: CHECK, "clearance not charted". Summary line gains "air draft 22.0 m + 1.5 m". |
| No air draft | 8 | Every span is a CHECK finding with its clearance; prompt *Add an air draft to check bridge spans*. |
| Safety Height under 2.0.0 | — | Help line already says "Used by S-101 2.1.0 and later". No dynamic warning; the pinned help line (§5.1) repeats it where it matters. |

## 4. Interactions

- **Choose an edition**: applies at once (D5). Undo restores the previous
  policy. Debounced ~300 ms so arrowing through the open list redraws once.
- **Match** (major.minor, §9.1): the edition comes from the dataset's DSID product specification
  edition; the library maps it to a bundled catalogue (§8).
- **Air draft / Required air gap**: committed on Enter or lost focus like Draft; empty clears; a negative or unreadable value reverts. Changing either re-runs the route check.
- **Safety Height**: positive values only; empty or invalid reverts (as Safety
  Depth does). A change re-renders loaded datasets like the other mariner
  settings.
- **Add a language**: typing a /B code (`fre`) offers the /T language (*French fra*); the stored code is always /T. The box filters the existing curated list (the codes in
  `BuildLanguageOptions`, localized names) by name or code. Typing three
  letters that aren't in the list offers *Use code "xxx"*, checked against
  ISO 639-2. Languages already listed are left out of the dropdown.
- **Move / Remove**: after a move, focus stays on the moved row; after a
  remove, it goes to the next row (or the previous one at the end).
- **System language row**: can be moved and removed like any other row (while
  another row remains); **Add a language…** offers *System language* again
  once it's removed.

## 5. Copy

Sentence case in running text. "Edition" is the user word for a catalogue
version (it's what the S-100 product specs say and what the Datasets warning
already says); version numbers appear bare ("2.1.0").

### 5.1 Catalogues activity

| Key | Text |
|---|---|
| `Catalogues_Edition_Header` | EDITION *(group header, same style as* FEATURE CATALOGUE*)* |
| `Label_CataloguesEdition` | Edition *(accessible name of the chooser)* |
| `Catalogues_Edition_LatestFormat` | Latest ({0}) |
| `Catalogues_Edition_Match` | Match each chart's edition |
| `Catalogues_Edition_AlwaysUse` | Always use *(item header, shown upper case)* |
| `Catalogues_Edition_PinnedFormat` | Always {0} *(closed box)* / item text is the bare version |
| `Catalogues_Edition_LatestItemHelpFormat` | Default. Older charts are converted to {0}. |
| `Catalogues_Edition_MatchItemHelp` | Each chart is drawn with the edition it was made for. |
| `Catalogues_Edition_PinnedLatestItemHelpFormat` | Stays on {0} when a newer edition is added. |
| `Catalogues_Edition_PinnedOlderItemHelp` | For comparing editions. |
| `Catalogues_Edition_LatestHelpFormat` | Every {0} chart is drawn with {1}. Charts made for {2} are converted when they load. *(2 = older editions, joined)* |
| `Catalogues_Edition_MatchHelpFormat` | Each chart is drawn with the edition it was made for. Charts made for an edition SoundCharts doesn't include use the latest, {0}. Neighbouring charts may look different. |
| `Catalogues_Edition_PinnedHelpFormat` | Every {0} chart is drawn with {1}, whatever edition it was made for. Charts made for {2} may be missing features, and Safety Height and all but your first language aren't used. *(the last clause only when pinning S-101 2.0.0)* |
| `Catalogues_Edition_CommandLineHelp` | Set on the command line for this session. Restart without --catalogue-version to choose here. |
| `Catalogues_Edition_UnavailableHelpFormat` | {0} isn't included in this version of SoundCharts. Your pin is kept, but charts are drawn with the latest, {1}, until you choose again. |
| `Catalogues_Edition_CustomNoteFormat` | Your custom {0} catalogue draws instead of the built-in one. |
| `Catalogues_Field_Included` | Included |
| `Catalogues_Field_InUse` | In use |
| `Catalogues_InUse_OneFormat` / `_ManyFormat` | {0} for 1 dataset / {0} for {1} datasets |
| `Catalogues_InUse_ConvertedFormat` | {0} converted from {1} *(appended after a comma)* |
| `Catalogues_InUse_FallbackFormat` | {0} by fallback |
| `Catalogues_Tag_Pinned` | Pinned |
| `Catalogues_Tag_Matches` | Matches charts |
| `Catalogues_Tag_PinUnavailable` | Pin unavailable *(warning tone)* |
| `Catalogues_Row_MatchFormat` | Matches each chart · {0} |
| `Catalogues_Details_PinnedFormat` | pinned to {0} *(appended to the summary)* |
| `Catalogues_UseLatest` / `Tooltip_CataloguesUseLatest` | Use latest / Draw every chart of this product with the newest included edition |
| `Catalogues_Toast_EditionFormat` | {0} is now drawn with {1}. *(1 = "2.0.0" or "the latest, 2.1.0"; followed by the existing Redrawn sentence)* |
| `Catalogues_Toast_MatchFormat` | {0} charts are now drawn with the edition each was made for. |
| `Tooltip_CataloguesEdition` | Which bundled edition draws this product's charts |

### 5.2 Datasets row and inspector

| Key | Text |
|---|---|
| `Datasets_Edition_SameFormat` | {0} · {1} *(S-101 · 2.1.0)* |
| `Datasets_Edition_DifferentFormat` | {0} · {1} chart, drawn with {2} |
| `Datasets_Edition_UnknownFormat` | {0} · drawn with {1} |
| `Tooltip_Edition_ConvertedFormat` | Made for {0} {1}. Converted to {2} when it loaded, so it draws like your other charts. |
| `Tooltip_Edition_DroppedOne` / `_DroppedManyFormat` | 1 value that {0} no longer has is left out. / {1} values that {0} no longer has are left out. |
| `Tooltip_Edition_OlderFormat` | Made for {0} {1} but drawn with {2}, as set in Catalogues. Features new in {1} are drawn with the default symbol, and values new in {1} aren't shown. |
| `Tooltip_Edition_MatchedFormat` | Made for {0} {1} and drawn with {1}. |
| `Tooltip_Edition_UnknownFormat` | This chart doesn't say which {0} edition it was made for, so it's drawn with the latest, {1}. |
| `Datasets_VersionWarning_NotIncludedFormat` | Made for {0} {1}, which SoundCharts doesn't include. Drawn with {2}; some features may be missing. *(replaces `SpecVersionAssessment.BuildMessage()` in the viewer, which is English-only today)* |
| `Pane_DatasetField_Edition` | Edition |
| `Catalogues_DrawnWith_ConvertedFormat` | Converted from {0} when it loaded. *(followed by `Tooltip_Edition_Dropped*` when any)* |

### 5.3 Object information

| Key | Text |
|---|---|
| `Pick_DrawnWithCaptionFormat` | drawn with {0} *(caption segment)* |
| `Pick_ConvertedTypeFormat` | This {0} chart encodes it as {1}. *(1 = the old type's catalogue name)* |
| `Pick_ValueNotInEditionFormat` | Value {0} from {1} isn't in {2} |

### 5.4 Chart display settings

| Key | Text |
|---|---|
| `Settings_SafetyHeight` | Safety Height *(Title Case like the other context parameters; a term linking `S-101/DisplaySetting/SafetyHeight`)* |
| `Settings_SafetyHeight_Help` | Bridge spans with a vertical clearance at or below this raise a navigation hazard alert on the chart. Set it to your air draft plus a margin. Route checks use each route's own air draft instead. Used by S-101 2.1.0 and later. |
| `Tooltip_SafetyHeight` | On the chart, a bridge span whose vertical clearance is missing or at or below this raises a navigation hazard alert (S-101 2.1.0 PC SafetyHeight). Route checks use the route's air draft and air gap. Metres, or feet when Depth Unit isn't metres. |
| `Settings_PreferredLanguages` | Preferred Languages *(term linking `S-101/DisplaySetting/PreferredLanguage`)* |
| `Settings_PreferredLanguages_Help` | Chart text in the first language a feature has. The list is tried in order; anything else uses the chart's default text. |
| `Settings_PreferredLanguages_SystemFormat` | System language: {0} *(code shown separately, mono)* |
| `Settings_PreferredLanguages_RowNameFormat` | {0}, {1} {2} *(row accessible name: "1, French fra")* |
| `Settings_PreferredLanguages_AddWatermark` | Add a language… |
| `Label_PreferredLanguagesAdd` | Add language *(accessible name of the add box)* |
| `Settings_PreferredLanguages_Add` | Add |
| `Tooltip_PreferredLanguagesAdd` | Add the language to the end of the list |
| `Settings_PreferredLanguages_UseCodeFormat` | Use code "{0}" |
| `Settings_PreferredLanguages_NeedsThreeLetters` | Needs three letters |
| `Settings_PreferredLanguages_FirstOnlyFormat` | Charts drawn with S-101 2.0.0, and S-401 inland charts, use only the first language, {0}. |
| `Settings_PreferredLanguages_NotCodeFormat` | "{0}" isn't an ISO 639-2 language code. Use three letters, such as fra or eng. |
| `Settings_PreferredLanguages_DuplicateFormat` | {0} is already in the list. |
| `Label_MoveUp` / `Label_MoveDown` | reused: Move up / Move down |
| `Label_RemoveLanguage` | Remove |
| `Tooltip_PreferredLanguagesMoveUpFormat` / `MoveDownFormat` / `RemoveFormat` | Move {0} up (Alt+Up) / Move {0} down (Alt+Down) / Remove {0} (Delete) |
| `Settings_PreferredLanguages_AliasFormat` | {0} {1} · from {2} *(add-box item when a /B code is typed: "French fra · from fre")* |
| removed | `Settings_NationalLanguage`, `Settings_NationalLanguage_Default`, `Tooltip_NationalLanguage` (`Language_System` is replaced by `Settings_PreferredLanguages_SystemFormat`) |

ISO 639-2/B to /T (D14, §9.5). The only resx string that says /B is
`Tooltip_NationalLanguage` ("Preferred 3-letter ISO 639-2/B code …"), which
this change removes; the new strings say "ISO 639-2" without a part. The
same claim is in code comments to correct in the same change:
`ViewerSettings.cs` (`NationalLanguage` summary),
`ViewModels/Settings/ChartSettingsPageViewModel.cs` (`AvailableLanguages`
summary and the comment in `BuildLanguageOptions`) and
`ViewModels/LanguageOption.cs` (class summary). `BuildLanguageOptions`
already produces /T codes, so stored values don't change.

### 5.5 Route check: air draft

"Air draft" matches the Passage card's existing *Draft* label (the route
strings use "draft", not "draught"); Safety Height's help uses the same word.

| Key | Text |
|---|---|
| `Routes_PassageAirDraft` | Air draft |
| `Routes_PassageRequiredAirGap` | Required air gap |
| `Tooltip_PassageAirDraft` | Height of the vessel's highest point above the waterline. Bridge spans whose charted clearance is at or below air draft + air gap are must-review findings. |
| `Tooltip_PassageRequiredAirGap` | Margin to keep between the air draft and a span's charted vertical clearance. Unset checks against 0. |
| `Routes_PassageHelp` (revised) | Draft enables the clearance check. Air draft checks bridge spans. Speed gives ETAs. Everything else is optional. |
| `Routes_SummaryAirDraftFormat` | air draft {0} |
| `Routes_SummaryAirDraftGapFormat` | air draft {0} + {1} |
| `Check_AddAirDraft` | Add an air draft to check bridge spans |
| `Tooltip_CheckAddAirDraft` | Opens the Passage card at Air draft |
| `RouteCheck_ClearanceFormat` | clearance {0} *(meta segment)* |
| `RouteCheck_BelowAirDraftFormat` | clearance {0}, below air draft + gap {1} |
| `RouteCheck_ClearanceNotCharted` | clearance not charted |
| `RouteCheck_OverheadOverTrackFormat` | {0} over the track *(localizes the formatter's English-only `OverheadOverTrackFormat`)* |
| reused | `Routes_PassageStatic` (static), `Routes_PassageFromFile` (from file), `Findings_GroupMustReview`, `Findings_GroupCheck`, `Findings_TagRouteCheck`, `RouteCheck_OnTrack` |

## 6. Shared wording with `s100` and MCP

| Concept | Viewer | CLI `--catalogue-version` | MCP `catalogueVersion` |
|---|---|---|---|
| Newest bundled, convert older | Latest (2.1.0) | `latest` (default) | `"latest"` |
| Edition the chart declares | Match each chart's edition | `match` | `"match"` |
| One version | Always 2.0.0 | `2.0.0` | `"2.0.0"` |

Reports and errors should say "drawn with 2.1.0", "converted from 2.0.0",
"made for 2.0.0" and "SoundCharts doesn't include" (CLI: "isn't bundled"),
so a user can match a CLI line to a viewer tooltip. An unknown value should
list the bundled versions, newest first, as **Included** does.

## 7. Automation ids and accessibility

New ids (never localized; per-row controls share one id):

| Id | Control |
|---|---|
| `Catalogues.Details.Edition` | Edition `ComboBox`; name `Label_CataloguesEdition`, help text = current help line |
| `Catalogues.Details.Edition.Help` | help `TextBlock` |
| `Catalogues.Details.Edition.Included` / `.InUse` | the two field values |
| `Catalogues.Details.UseLatest` | **Use latest** button |
| `Datasets.Inspector.Edition` | inspector Edition value |
| `Datasets.Inspector.DrawnWith.Conversion` | the converted line |
| `PickReport.ConvertedType` | "This 2.0.0 chart encodes it as …" |
| `PickReport.Attribute.NotInEdition` | the muted value row |
| `Settings.SafetyHeight` | `TextBox`; name `Settings_SafetyHeight`, help `Tooltip_SafetyHeight` |
| `Settings.PreferredLanguages` | the `ListBox`; name `Settings_PreferredLanguages` |
| `Settings.PreferredLanguages.Row` | each `ListBoxItem`; name from `RowNameFormat` |
| `Settings.PreferredLanguages.Row.MoveUp` / `.MoveDown` / `.Remove` | row icon buttons |
| `Settings.PreferredLanguages.Add` | add `ComboBox`; name `Label_PreferredLanguagesAdd` |
| `Settings.PreferredLanguages.AddButton` | **Add** |
| `Settings.PreferredLanguages.Error` / `.Note` | error and first-language note |
| `Routes.Passage.AirDraft` | Air draft field; name `Routes_PassageAirDraft`, help `Tooltip_PassageAirDraft` |
| `Routes.Passage.RequiredAirGap` | Required air gap field; name `Routes_PassageRequiredAirGap`, help `Tooltip_PassageRequiredAirGap` |
| `Routes.Check.Summary.AddAirDraft` | the *Add an air draft* prompt, a link button that focuses `Routes.Passage.AirDraft` (as `Routes.Check.Summary.AddDraft` does for Draft) |
| removed | `Settings.NationalLanguage` |

Unchanged ids whose text changes: `Datasets.Row.Subtitle`,
`Datasets.Row.VersionWarning`, `Datasets.Inspector.DrawnWith`,
`Catalogues.Row` (its accessible name gains the tag),
`Routes.Passage.Summary`, and the finding rows (their `Title` name and
`Tooltip` help text are unchanged; the meta line gains the clearance).

Accessibility:

- Row icon buttons are named "Move up" / "Move down" / "Remove" with the
  language in `HelpText` and the tooltip, and the shortcut in
  `AcceleratorKey`. Disabled buttons (Move up on the first row) leave the tab
  order; the row's keyboard gestures are the main path.
- After a move or remove, raise a live-region announcement where Avalonia
  supports one ("French moved to position 1"); at minimum the row's name
  carries its new number.
- The *Always use* item header is a non-selectable item, hidden from
  automation (`AccessibilityView="Raw"`); the pinned items' names are
  "Always 2.0.0", not the bare version.
- Colour is never the only cue: the attention subtitle also says "drawn with
  2.0.0" against "2.1.0 chart", and the *Pin unavailable* tag is words. A span below air draft + gap is
  told apart by its MUST REVIEW group heading and octagon, not only red.
- `LiveAccessibleNameTests` gets cases for the language list and for
  Catalogues details with the Edition group.

## 8. Library dependencies

1. Per dataset: the declared edition, the edition that drew it, why (policy,
   match, fallback, unknown) and, when converted, the count of values dropped.
2. Per feature: original feature type code when conversion renamed it, and
   dropped attribute values (code and old value).
3. Bundled editions per product, newest first, with FC/PC version and date;
   and the DSID edition → catalogue mapping used by Match.
4. A policy setter that evicts and redraws (through `CatalogueRegistry`),
   and `MarinerSettings` gaining `SafetyHeight` (length) and an ordered
   `PreferredLanguages` list, with the first element passed as
   `NationalLanguage` to 2.0.0 and S-401. Language codes normalised to
   ISO 639-2/T, with a /B → /T alias table.
5. Chart reference resolves the product's edition from the policy (D15).
6. Route check: `PassagePlan` (or `PassageLeg`) gains an optional
   `AirDraft` and `RequiredAirGap` beside `Draft` and `RequiredUkc`; the
   chart check portrays with `SafetyHeight` = air draft + air gap; overhead
   findings carry the span's vertical clearance (or that it's missing) in
   `HazardDetails`, and a span at or below the threshold is
   `RouteFindingGroup.MustReview`. Without an air draft, portrayal runs with
   no effective Safety Height so every span is reported, as today.

## 9. Decided

The product owner decided the open questions on 2026-12-02.

1. **Match granularity.** Match uses major.minor: a 2.0.1 chart uses 2.0.0.
   A chart whose major.minor isn't bundled falls back to Latest.
2. **Older pin, newer chart.** Drawn as-is, with no backward conversion.
   Unknown feature types use the default symbol; the Datasets row keeps the
   attention subtitle and its tooltip says so (D7).
3. **Pinned version no longer bundled.** The saved pin is kept, charts are
   drawn with Latest, and the pin shows as unavailable until the user
   changes it (*Pin unavailable*, frame 5).
4. **Chart reference** follows the policy: the pinned version, else Latest;
   Match uses Latest. No separate picker (D15).
5. **Language codes.** S-100 Ed 5.2.1 (for example the `language` attribute
   definitions) and S-101 2.0.0 specify ISO 639-2/T (`eng`, `fra`, `deu`).
   SoundCharts stores /T and accepts /B on input as aliases normalised to /T
   (D14, §5.4).
6. **Air draft and the span alert.** The span alert surfaces in the route
   check: its hazards check reports features whose portrayal raises
   NavHazard, and bridges count as overhead features. In 2.0.0 every Bridge
   raised NavHazard; in 2.1.0 only SpanFixed and SpanOpening with clearance
   missing or at or below SafetyHeight do. A route gets an optional air draft
   beside its draft, and the check portrays with Safety Height = air draft +
   a required air gap, reporting spans below it (D16–D18, frame 8). The
   Chart display Safety Height stays separate and drives only the chart
   view. Per-leg air draft overrides are left for later.
7. **Water level and clearances.** Out of scope; proposed in
   [Water level adjustment of vertical clearances](clearance-water-level-adjustment.md).
8. *(Merged into 6.)*
9. **Map hint for mixed editions under Match.** None; the help line and the
   In use field cover it.

## 10. Decided during implementation

The product owner accepted these on 2026-12-04, after #1918.

1. **S-57 cells don't follow the policy.** The S-57 → S-101 translation
   produces the latest edition's feature types (`SWPARE` becomes
   `HighConfidenceDepthArea`, S-101 FC 2.1.0), so a 2.0.0 pin couldn't draw
   them correctly. S-57 cells are always drawn with the latest S-101 edition.
   Their Datasets row says so ("S-57 · drawn with S-101 2.1.0") and the tooltip
   says the Edition setting doesn't change them
   (`S57DatasetProcessor.DrawnWithEdition`). Inland cells drawn with S-401,
   bundled at one edition, show no edition.
2. **The air draft is compared under either edition.** D18 said that under a
   2.0.0 pin the air draft isn't compared. The route check reads each span's
   charted clearance (`verticalClearanceValue`) and compares it with air
   draft + air gap itself, so a span inside the cross-track limits at or below
   it is Must review whichever edition draws the chart; spans near the route
   stay Info. Under 2.0.0 every span still raises NavHazard, so spans above
   the air draft are listed to check, as without an air draft
   (`docs/route-checks.md`, *Bridge spans and air draft*).
