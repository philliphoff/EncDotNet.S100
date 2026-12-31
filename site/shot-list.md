# soundcharts.app: capture shot list

Draft, 2026-10-03. This file lists the screenshots, loops and brand assets for the
SoundCharts landing page (this Astro site). Every image slot on the page is a
`<Shot id="…">` that uses the shot ID listed here. Drop a capture into
`src/assets/shots/<ID>.png` and the page picks it up in place of the stand-in or
placeholder. Run `npm run dev`, or open the built page with `?review`, to see the
IDs.

The site lives at **soundcharts.app**, so the page should look international.
The hero can stay in Puget Sound because that's where the name comes from. The
product grid and feature shots are spread across the UK, Europe, Asia-Pacific and
US waters. US cells are used where they are the best public-domain data, not
because they are home waters.

## Capture conventions

These apply to every shot unless a shot says otherwise.

| Setting | Value |
|---|---|
| Window | `--window-size 1600x1000` on a Retina display, so captures come out at 3200×2000 px. |
| Capture | Use `capture_app_screenshot` (whole window, chrome included) for app shots. Use `render_to_image` (map only) for product tiles. |
| Chrome theme | Dark for the hero and feature rows, with a Light twin (`<ID>.light.png`, `--theme light`) of each Day-palette window shot for visitors on a light system theme. |
| Palette | Day unless the shot says otherwise. Use `set_palette`. `render_to_image` ignores palette changes, so check palette shots with `capture_app_screenshot`. |
| Basemap | Bundled Natural Earth, not OSM. This removes the OSM attribution and gives a cleaner look. |
| Clean state | Run `dismiss_notification` for everything, then `await_render_idle` before each capture. Use no crash markers and a fresh `--data-dir`. |
| Time | Launch with `--mcp-test-hooks` and pin `set_test_clock`, so the Live and Expired states and timeline labels come out the same on every run. |
| Status bar | Make sure the cursor readout shows a sensible position. Move the pointer onto the map, or accept an empty readout. |
| Output | Save to `site/src/assets/shots/<ID>.png` (e.g. `H1.png`, `F1a.png`, `F7-night.png`). The build makes the AVIF/WebP sizes. Loops are MP4 (H.264) plus WebM, ≤ 3 MB, silent, with a poster frame. |

The capture script should be one .NET file-based app (`site/capture/capture.cs`,
using the `ModelContextProtocol` client) with one function per shot, so any shot can be taken again after a UI change. Loops are
frame sequences (`step_time` / `set_view_time` → `render_to_image`) joined with
`ffmpeg`, or a screen recording where real UI motion matters (F4, F5).

## Data licensing check (blocks publishing, not capture)

| Source | Status |
|---|---|
| NOAA ENC (S-57), NOAA S-102/S-104/S-111 on AWS | US public domain. Safe; credit NOAA. |
| USACE inland IENC | Public domain. Safe; credit USACE. |
| UKHO trial S-101/102/104/111 (`~/Downloads/Complete S10X datasets`) | *Data Exploration Licence* (v0.2, May 2020). **Not for the public site without written permission** (read 2026-10-03, see below). |
| IC-ENC S-101 producer cells | *Product Development and Testing Licence* v1.2, signed 2026-06-09, expires 2027-06-09. **Not for the public site without written permission** (see below). |
| IHO S-101 test dataset (`101AA00DS0010`, the current P01/F1a stand-in) | Producer code `AA` is the IHO test producer, not UKHO or IC-ENC. Probably fine, but **check the terms it was distributed under** before it appears on the site. |
| Repo fixtures (`tests/datasets/*`) | Ours or from spec samples. Safe. Some are synthetic and look it. |
| Natural Earth basemap | Public domain. |
| NOAA NCEP GFS and GFS-Wave on AWS (`noaa-gfs-bdp-pds`) | US public domain. Safe; credit NOAA. |
| NOAA NHC advisory GIS files (nhc.noaa.gov forecast archive, best track) | US public domain. Safe; credit NOAA NHC. |
| NOAA NWS WPC coded surface bulletins (CODSUS), fetched from the Iowa Environmental Mesonet's archive of NWS text products | The product is NWS's, US public domain. IEM only archives it. Safe; credit NOAA WPC. |
| NOAA AOML geostrophic currents (`miamicurrents`, NOAA CoastWatch ERDDAP) | US public domain. Safe; credit NOAA AOML. |
| NASA JPL MUR SST v4.1 (`jplMURSST41`, NOAA CoastWatch ERDDAP) | Free and open (NASA JPL PO.DAAC, GHRSST); no restrictions on use, citation requested. Credited in `#weather-notice`. |

Shots marked ⚖ depend on one of the uncleared rows. Each of them has a fallback.

**Licence reading (2026-10-03, not legal advice).** The UKHO and IC-ENC licences
use almost the same template. Neither covers screenshots on a public product
website:

- Display is allowed only "on your own equipment" to demonstrate an idea to
  potential customers or backers. Showing it to anyone else needs UKHO/IC-ENC's
  prior agreement.
- Publishing "small extracts" is allowed in articles and at events meant to
  share knowledge (papers, trade journals, conferences). A product landing page
  is not that.
- Both forbid making the data available to third parties, or creating products
  or services that used the data, beyond what is listed. Anything more needs their
  agreement first, and both licences invite you to ask.
- When the licence ends, you must destroy the data, *including where it is
  embedded in other material*. That would mean taking the images off the site.
  IC-ENC's licence expires 2027-06-09.
- If permission is given: show "Not to be used for Navigation" with the images,
  acknowledge the source, and don't use UKHO or IC-ENC branding.

So the default is NOAA and USACE data only. The Solent and IC-ENC shots come in
only with written permission from UKHO and IC-ENC.

**Decision (2026-10-03):** capture with NOAA charts only. Phillip is asking UKHO
and IC-ENC about screenshot use. Until they reply, every ⚖ shot uses its NOAA
fallback.

---

## H: Hero

### H1 · Multi-product hero, Day
- **Purpose:** first thing anyone sees. It should show "this is a real app, and
  those are layered marine data" in under two seconds.
- **Where:** the entrance to Chesapeake Bay, with both shores, the Bridge-Tunnel and
  the Thimble Shoal and Chesapeake channels in frame.
- **Data:** NOAA ENC `US4VA1BE` and `US4VA1BF`, the NOAA S-102 tiles of the same
  names, and S-111 currents from the latest `cbofs` run.
- **State:** the **Legend** open on the right and the **Timeline** at the bottom, live
  in the currents run. Display category Display Base, so names and lights don't
  crowd the arrows. The clock isn't pinned: a stopped one puts **Not happening
  now** on the map, so the time and the currents differ from one capture to the next.

### H2 · Same view, Night
- Same as H1, with the palette set to Night and the S-100 Night chrome. This is used by the
  page's Day/Dusk/Night switch and in the palette row (F7).

### H3 · Same view, Dusk
- Same as H1, with the palette set to Dusk.

### H4 · Hero loop (optional, replaces the H1 still on wide screens)
- 8 s, seamless. A slow pan and zoom into Elliott Bay (about 1:150k → 1:40k)
  while S-111 arrows animate through 6 time steps. Poster frame = H1.
- Build: script `set_viewport` keyframes and `step_time` and render the frames
  headless. If panel or chrome motion is wanted, use a screen recording.

---

## P: Product grid ("one map, many layers of the sea")

Square tiles, 1200×1200 rendered (`render_to_image` with `width=height=1200`),
map only, Day palette, no chrome. Each tile gets a plain-language caption under
its spec number. Order is listed below; the grid shows 12 on desktop and
8 on phones (`*` marks the 8).

| ID | Spec · caption | Data & place | Notes |
|---|---|---|---|
| P01* | S-101 · Electronic charts | UKHO trial S-101, Solent ⚖, or IC-ENC Denmark/Netherlands ⚖ | The next-generation ENC. Fallback: S-57→S-101 (P02) at a European location using SHOM `ENC_FR` cells ⚖. |
| P02* | S-57 · Today's charts, translated | NOAA `US5WA*`, Deception Pass or San Juan Islands | Shows that the large existing S-57 world works too. |
| P03* | S-102 · Bathymetry | NOAA S-102, Columbia River mouth or Puget Sound | Use the colour ramp at full strength. It is the most striking tile. |
| P04* | S-104 · Water levels | UKHO trial S-104, Solent ⚖ / NOAA Charleston pilot (`tests/datasets/S104`) | The gridded tile needs `set_dataset_state` to make it visible. |
| P05* | S-111 · Surface currents | NOAA `cbofs`, Chesapeake Bay mouth | Arrow field over the bay. |
| P06* | S-124 · Navigational warnings | `tests/datasets/S124/navwarn_mixed.gml` over an S-57 base | Fixtures are synthetic. Put them over a real chart so they read well. |
| P07* | S-125 · Aids to navigation | `tests/datasets/S125/aton_chesapeake.gml` over NOAA Chesapeake | |
| P08* | S-411 · Sea ice | `tests/datasets/S411/cis_seaice_synthetic.gml` | Egg codes look distinctive and unusual, which works well here. |
| P09 | S-421 · Route plans | `tests/datasets/S421/RTE-TEST-GFULL.s421.gml` | Or reuse a crop of F4. |
| P10 | S-129 · Under-keel clearance | `tests/datasets/S129/12900MCTDS200TS.gml` | |
| P11 | S-401 · Inland waterways | USACE IENC, Mississippi at St. Louis or Ohio River locks | Shows that this isn't only open water. Choose a stretch with bridges and locks. |
| P12 | S-131 · Harbour infrastructure | `tests/datasets/S131/harbour_typed.gml` | |

Not in the grid but listed in the standards table: S-122, S-127, S-128, S-201.

---

**P01 (2026-10-04):** real S-101 from the Canadian Hydrographic Service S-100 sample package (Nov 2025), Quebec City harbour cell 101CA00P468N0712W at 1:12 000. Unblocked by #754 (S-102 no longer suppresses S-101 depth areas outside its coverage). CHS licence: non-commercial use with the CHS notice, which is in the footer (`#chs-notice`) and credited under the tile; the data is read from a local copy (`--chs`) and never committed.

**P08 (2026-10-04):** US National Weather Service sea-ice analysis for Alaska (public domain), the latest chart from the BSH/BSIS S-411 Ice Portal (https://www.bsis-ice.de/IcePortal/). NWS publishes it in a continuous longitude frame (≈175°E–225°E), and `set_viewport` only accepts −180…180, so the recipe centres on the antimeridian at 1:10 000 000.

**The manifest:** `src/assets/shots/manifest.json` (written by capture.cs) is the exact record of each shot: datasets with source, licence, file and forecast run, the recorded viewer calls (viewport, palette, category, panels, clock), and capture times. `--manifest-only` refreshes it without replacing images; such entries have `imageMatchesRecord: false`. The descriptions below are the original plan and may not match the captures.

**Status (2026-10-03):** captured by recipe: P02, P03, P04 (S-104 over the ENC since #742), P05, P06, P08, P09, P10, P11. Still on README stand-ins:
- P01: native S-101 cells still render a blank map in the viewer after #739 (the pipeline produces instructions and the CLI renders fine). The recipe uses IHO DS0020 and skips itself while the map is empty.
- (P07 is now captured: S-125 derived from the NOAA Elliott Bay cells, portrayed with the S-101 AtoN rules since #750, over the chart at the Standard display category.)

P12 is now captured from S-131 derived from the NOAA Elliott Bay cells (berths, dolphins, anchorages, harbour facilities) by `GmlDeriver` in capture.cs.

## F: Feature rows

Use window captures here, because the chrome is part of what's being shown.
Crop to the relevant part of the window and keep the title bar, so it still reads
as a desktop app.

### F1 · Layered by the S-98 rules, not by load order (before/after slider)
- **Captured (2026-10-03) at the Chesapeake Bay entrance** (moved from Elliott Bay so all three stops are real): NOAA ENC US4VA1BE/BF → + S-102 102US004VA1BE/BF → + S-111 cbofs (latest run). The + Depths step is subtle (~11% of pixels change), because S-102 is portrayed in the same depth zones as the ENC.
- **Location:** the Bridge-Tunnel at the Chesapeake Bay entrance, closer in than H1.
- **Frames:** F1a S-57 chart only → F1b + S-102 depth shading → F1c + S-111
  currents. Use `set_dataset_state` between frames and keep the viewport fixed.
- **Use:** a three-stop slider on the page.

### F2 · Time: tides and currents on one timeline (loop)
- **Location:** Chesapeake Bay mouth (NOAA `cbofs` S-111 + S-102 twins).
  The ⚖ alternative is the Solent (S-104 + S-111), where the tide is famous.
- **State:** Timeline expanded, showing the zoomed run with axis labels, the Now
  marker and the step menu (#708 UI). Datasets panel open with layer times (#709).
- **Loop:** 6–8 s of stepping forward through about 12 steps. Then a
  **screen-recorded** 3 s of dragging the scrubber.
- **Blocked on:** Timeline slices #710 (lanes) and #711 if we want the finished
  timeline in the shot. Capture a provisional version now and redo it when
  #707 closes.

### F3 · Click anything: Object Information
- **Location:** Elliott Bay. Pick a lit buoy or a light near Alki Point
  (`pick_features`), then open the Object Information panel with decoded attributes.
- **Second variant (F3b):** pick an S-104 station so the embedded
  time-series chart appears (UKHO Solent station file ⚖ / NOAA station data if
  available).

### F4 · Plan a route
- **Location:** Seattle → Bremerton via Rich Passage, about 7 waypoints.
  Build it with `create_route` and `append_waypoint`. Mix great-circle and
  rhumb-line legs.
- **State:** Routes panel open with the leg table (distance and bearing per leg),
  and one waypoint selected on the map.
- **Optional loop:** screen recording of dragging a waypoint while the leg
  figures update live.

### F5 · Find data without hunting for files: the Library
- **State:** Library panel showing the NOAA S-102 AWS source faceted by
  region, and the map zoomed out to the US West Coast with coverage-area outlines
  (`AreaScaleThreshold` view). Include one area in the Update (amber) state.
  Second variant (F5b): S-111 forecast models with run and expiry state.
- **Data dir:** a seeded `collections.json` in a scratch `--data-dir`, as in
  the MCP validation recipe. Never use the real profile.
- **International angle:** also show the IC-ENC local collection with its
  20 country groups (group names only; nothing rendered) ⚖ check.

### F6 · Live overlays: own-ship and AIS (replaced by T1–T4)
- **Replaced (2026-12-14):** own ship and AIS now have their own Traffic section; see [T: Traffic section](#t-traffic-section). The notes below fed into it.
- **Deferred (2026-10-03):** left off the page for now while own-ship and AIS are still experimental.
- **Location:** Elliott Bay ferry lanes, or the Strait of Singapore for a
  much busier and more international scene.
- **State:** `set_own_ship` on a ferry route, with AIS targets streaming from
  aisstream.io. Vessels panel open.
- **Caution:** live AIS is real vessel data. Either crop it so names and MMSIs
  can't be read, or use a recorded or synthetic target feed. Using a replay is better
  in any case, because the shot must be repeatable.

### F7 · Day / Dusk / Night (`F7-day`, `F7-dusk`, `F7-night`)
- Three crops of the **same** viewport side by side (H1 / H3 / H2, or a
  tighter 1:15k harbour crop). These need window captures (palette is not
  reflected in `render_to_image`).

### F8 · Validation (small card)
- **Captured (2026-10-03)** after #737/#741: NOAA ENCs and S-102 now validate clean. The `F8` recipe loads candidates over NOAA ENC US4VA1BF (the S-125 `aton_chesapeake.gml` fixture, synthetic, and NOAA's S-111 CBOFS tile, which has a few genuine 360° directions). It selects the one with the most located findings (S-125: 2 findings, both drawn as overlay markers), closes the rest and opens its Validation tab.

### F9 · ECDIS display controls (small card)
- ECDIS Display Controls panel open (display category, safety contour, four
  shades) next to a chart that shows the effect, e.g. a shallow harbour entrance.

### F10 · Check route (Passage section)
- **Captured (2026-10-23)**, with the Light twin. A deep-draft passage into
  Charleston Harbor: Fort Sumter Range (inside the jetties) up the federal
  channel to the Wando River Turning Basin, 9 waypoints and 9.8 NM. The turns are
  where the reaches' `DRGARE` centrelines meet. 14.5 m draft, 1 m required UKC,
  10 kn, departing 08:30 Eastern on 2025-12-18 on a falling tide, with the clock
  pinned there and the viewer run with `TZ=America/New_York`.
- **Data:** the NOAA harbour-scale cells `US5CHS*` (public domain) and NOAA's
  S-104 pilot tile `104US004SC1CO` (repo fixture, 2025-12-17 12Z run, public
  domain), which covers the whole route, so there is no tile seam on it.
  Band-4 cells are left out because every view is at harbour scale. Three fixes
  this scenario needed are in main: #1029 (`US5CHSED` didn't load), #1031
  (route checks took the band-4 cell's 0–1.8 m harbour area over the harbour
  cells) and #1030 (translated S-57 cells now state their sounding datum).
- **State:** Routes panel on **Check route** showing "Below your UKC setting in 3
  places" (min 0.5 m) with the departure windows, the first below-UKC finding
  selected and zoomed to (the turn into Hog Island Reach, 1:9 000), the
  Clearance profile with the S-104 water level and the departure strip, and
  the map legend open. The band is dashed because the depth comes from the ENC
  rather than S-102 (lower confidence by design).
- **Warnings:** `SyntheticWarnings` in capture.cs writes four fictitious
  S-124 Ed 2.0 datasets (series SAMPLE, "Sample Hydrographic Office
  (fictitious)", numbered for the departure's year) to `.cache/synthetic/`,
  dated around the departure: 201/25 dredging area across leg 3 → 4 (Rebellion
  Reach) and 203/25 cable laying across leg 6 → 7 (Hog Island Reach), both
  Must review; 202/25 log adrift near leg 2 → 3 (Check); 204/25 regatta off
  Sullivan's Island that starts four days later (Info). No live
  warnings, so no licence question.
- **F10-night was dropped (2026-10-22):** the Palettes section right below
  already shows Night, so F12 and the CI card are two wider minis instead.

### F11 · Navigational warnings on the route
- **Captured (2026-10-23)**, with the Light twin. The F10 set-up, then the
  Navigational warnings panel in **On {route}** scope and SAMPLE 201/25
  selected, so Object Information opens its card with the "Crosses route ·
  leg 3 → 4" row. Framed on Rebellion Range around the dredging area (the
  1:12 000 cells don't draw at the whole-route scale), map legend and the
  bottom dock closed. Check route folds Object Information to an edge tab, so
  the recipe opens the PickReport panel and invokes
  `Dock.ObjectInformationEdge`.

### F12 · From warning to finding (small card)
- **Captured (2026-10-23)**, with the Light twin. The F11 state, cropped to
  16:9 from a 3× window capture (it fills a half-width card): as wide as the
  Warning card, from its top (bounds from `ui_tree`, which line up with the
  capture), so the header, the route row and the classification all show.

### F13 · Catalogues from around the world (Library section)
- **State:** a world view with the Library panel open and empty, and the **Add
  online catalogue** directory opened from its quick button: the known
  catalogues grouped by region (NOAA, USACE, Canada's S-124 over SECOM, the
  European inland ENC catalogues), the SECOM registry button and Add a
  catalogue by URL. No data is downloaded.
- **Light twin:** yes (`--theme light`).

### F14 · Split map (Viewer section, full row)
- **Recipe `F14`.** Shilshole Bay and the approach to the Ballard Locks, split
  in two: the next low water on the left and the next high water on the right,
  on a spring tide (clock pinned to 2026-01-03 03:00Z: low water -1.1 m, high
  water 3.8 m). NOAA ENCs and S-102, with the depths adjusted by NOAA tide
  predictions (there's no S-104 for Puget Sound), so the shoals change shade
  between the maps. Views linked, times not; each header's chip reads **LW** /
  **HW**, and the Timeline is open with a cursor per map.
- The viewer starts with **Water level adjustment** on for this shot only
  (`WaterLevel: true`, a startup setting), and downloads the tide station list
  from the mirror on first use.

### F16 · Cross section (Passage section, full row; home page card)
- **Recipe `F16`.** The checked Charleston route with NOAA S-102 over it, check mode
  off, and a section drawn across Hog Island Reach: the line and its navigable width
  on the chart, and the seabed, keel and width over the day in the bottom dock.
  Display category Display Base.

### F17 · Forward-looking sonar (Passage section, full row)
- **Recipe `F17`.** The sonar simulator off Shilshole Bay Marina: own ship at 5 kn, an
  uncharted shoal added ahead, the swath as **Difference**, and the **Sonar** panel.
  Compared with the chart through NOAA tide predictions at the present time, so the
  water level, and with it the depths, differ between captures. Display Base.
- Keep the simulated stamp in view, and the page's text saying it's a preview.

### F15 · Chart reference / Why this symbol (not on the page yet)
- **Recipe `F15`.** The lateral buoy from F3 picked, Object
  information open with **Why this symbol** unfolded under **Drawn as**, and the
  **Chart reference** activity searched for "lateral buoy".
- Superseded by `R2` and `R3`. F3 stays as the Inspect row's image: at page size
  F15 is three crowded columns, and it doesn't show the decoded attributes the
  row's copy leads with.

### L1 · Languages (Viewer section, full row with tabs)
- **Recipes `L1-nb`, `L1-fr`, `L1-ja`.** The same view of Elliott Bay (NOAA ENCs
  and S-102) with **Display controls** open, in Norwegian Bokmål, French and
  Japanese. The viewer starts with `--language` and that language's number and
  date formats.
- That panel, because nearly all its text is translated. Panels that list
  names from the S-100 catalogues, such as **Legend** and **Object Information**,
  show them in English in every language.
- The **Chart + bathymetry** view is on, so its row is highlighted, the panel
  shows S-101 and S-102 as loaded, and the chart draws no English names.
- **Another language:** add a recipe with its tag, then add the tag to
  `languageShots` in `src/data/languages.ts`. The row's list of languages needs
  no edit.
- **Light twin:** yes (`--theme light`).

## R: Legend and reference section

NOAA data only, both themes (`--theme light`).

- **`R1` · Legend.** The Chesapeake Bay entrance, NOAA ENCs and S-102, with the Legend
  tab on **In view** and the **Pillar buoy, lateral red** row ringed on the map.
- **`R2` · Why this symbol.** The rock off Magnolia Bluff (near 47.6337, -122.4041)
  drawn as an isolated danger, with **Why this symbol** unfolded: its depth is less
  than the 10 m safety contour.
- **`R3` · Chart reference.** **Open as page** searched for "buoy", with Lateral
  Buoy's shape and colour table scrolled into view.
- **`R4` · Before and after** (card). The **Simplified symbols** setting's entry in the
  Reference tab, cropped to 16:9 with the edge of the map.
- **`R5` · Exported reference** (card). The index page of `s100 reference export`
  in headless Chrome: Day for the light site, Dusk for the dark one, because Night
  glyphs are too dim at card size. Needs Google Chrome (or `CHROME`).

## T: Traffic section

AIS and own ship. Live AIS is real vessel data: don't capture from a live feed.
Use the synthetic replay in [`capture/ais/elliott-bay.nmea`](capture/ais/elliott-bay.nmea),
written by [`capture/ais/generate.cs`](capture/ais/generate.cs)
(`dotnet run site/capture/ais/generate.cs`). Every vessel in it is invented
(names, call signs, and MMSIs under MID 200, which no country is allocated). The
generator checks that each sentence decodes with `NmeaAisDecoder` and that only
the T3 vessel is inside the Standard close approach limits of own ship.

- **The scene:** 24 vessels in Elliott Bay and the main channel past West Point:
  ferries on the Bainbridge and Bremerton runs, an inbound container ship
  (13.5 m draught, so **Deep draught**), two tankers at anchor with hazardous
  cargo types (**Dangerous cargo**), a tug towing (**Tow**), harbour tugs, a pilot
  boat, a patrol boat, fishing boats off Alki and sailing and pleasure craft off
  Shilshole.
- **Fixed reports:** each vessel is one type 5 and one type 1 message. NMEA has
  no time, so reports are stamped when received, and each loop of the log (about
  10 seconds) puts the vessels back in place. Don't pin `set_test_clock`: own
  ship runs on the system clock, so the close approach figures would disagree.
  The log has no history, so there are no past tracks.
- **Own ship** (T2, T3) isn't in the log: `set_own_ship` it at 47.6320,
  -122.4198, COG 323.2, 10 kn, on leg 3 of the F4 route. **KESTREL BAY**
  (MMSI 200000202) then passes 0.2 NM off in 7 minutes.
- **Loading it:** the viewer has no MCP tool to add an AIS input or the **AIS
  targets** feed, so the T recipes (`Traffic:` flags) start the viewer with them
  in its settings file: the log as a `Receiver` input under `AisOverlay.Inputs`
  (a file path replays in a loop, one line every 100 ms, so the scene arrives in
  about 10 seconds), `ais.aisstream` (the feed's id) in `SourceDatasets`, and
  where the shot needs them the West Point watch area under `Watch` (T2, T4) and
  the status bar (T3). Between T shots the recipes close every dataset but the
  feed.

### T1 · AIS traffic
- **Recipe `T1`.** Elliott Bay with the replay and the **Vessels** panel open.
  The container ship NORTHWIND TRADER (**Deep draught**), the anchored tankers
  (**Dangerous cargo**) and the towing tug (**Tow**) show their tags' rings and
  labels. No past tracks: the replay has no history.

### T2 · Simulated own ship (mini)
- **Recipe `T2`.** Framed as a test tool, not a navigation
  feature: own ship on **Track** along the F4 route at 10 kn, on leg 3 at the
  south edge of the West Point watch area, with the **Own ship** panel open.

### T3 · Close approach
- **Recipe `T3`.** Own ship as in T2 and KESTREL BAY passing 0.2 NM
  off in 7 minutes: its ring, name, distance and time, and the labelled link
  between the passing points. **Traffic ahead** in the **Routes** panel, and the
  **TRAFFIC** indicator in the status bar.

### T5 · Fleet (Traffic section, full row; home page card)
- **Recipe `T5`.** The replayed traffic with a made-up fleet, Northwind Lines, in the
  **Vessels** panel: one ship on its route, CASCADE RORO off track with the dashed line
  to its route, one with no route, and one that hasn't been heard. The fleet's ships
  are matched by MMSI, because the replay's IMO numbers fail the check digit.

### T4 · Watch areas (mini)
- **Recipe `T4`.** The **Watch** panel's **Areas** tab with the
  West Point area outlined (drawn, seeded through the settings file: there's no
  MCP tool for watch areas), its North sector under **My sectors**, and the
  replayed traffic in it. A charted VTS area would read better, but needs a chart
  that encodes one and the **Watch this area** pick, driven through the UI tools.

## W: Weather section

The Weather section (`Weather.astro`, after Passage) has six feature rows, W1–W6, and three
minis, W8, W9 and W7. Weather is drawn over NOAA charts, so every scene except W7 sits in US
waters, framed so the weather stays inside the charts the Library downloads (`CoastalCharts`:
NOAA ENC cells of usage bands 2 and 3, or 1 and 2 for W5, over the box). Each recipe pins its
own moment, so it reproduces without live weather, and the viewer runs in UTC (`TimeZone:
"UTC"`) so times read as the data gives them. Window shots have Light twins; the minis W8 and
W9 are map-only (`render_to_image` at 1280 × 720 logical, 2560 × 1440 px, so the band 3 charts
still draw at the frame's scale).

### W1 · Wind and waves over the chart
- **Done (2026-10-28).** Off Cape Hatteras (33.62–37.8 N, 76.75–71.0 W),
  Display Base: the NOAA ENC cells of usage bands 2 and 3 over the box
  (US2ATLOC and 17 `US3…` cells, checked against NOAA's ENC product
  catalogue), downloaded and opened by the Library from its NOAA ENC source
  for North Carolina. At this scale only the band-2 cell US2ATLOC draws, so
  the box's west and south edges sit just inside it and no chart seam shows.
  NOAA GFS-Wave HTSGW, PERPW and DIRPW on the Atlantic 0.16° grid and GFS
  10 m UGRD/VGRD and PRMSL, six hours into a run on AWS (`noaa-gfs-bdp-pds`,
  public domain), cut by byte range from each file's `.idx` into
  `.cache/gfs/`. The view time is that step. Display controls is open on its
  **Weather** switches (isobars on, wind speed fill and wave arrows off, the
  defaults). Window capture, with the Light twin.
- **Run:** the latest run (2026-10-28 18Z) was calm, so the shot pins
  Hurricane Erin's closest pass, GFS 2025-08-21 00Z +6 h:
  `dotnet run site/capture/capture.cs -- --only W1 --gfs-run 2025082100`,
  then again with `--theme light`. Without `--gfs-run` the recipe takes the
  latest run. The manifest records the run.
- **Found while capturing:** the viewer dropped every wind barb whose symbol
  hadn't been drawn before a fresh framing (all barbs over 20 kn here) until
  the view moved. Fixed in the arrow renderer; the shot was taken with that fix.
- **Credit:** the footer's weather note (`#weather-notice`) covers NOAA and the
  other weather providers.


### W2 · Sea temperature and currents
- The Florida Straits (23.3–28.2 N, 83.6–76.4 W) at Display Base over the
  Library's band 2/3 NOAA ENCs for Florida: NASA JPL MUR SST for 2025-02-10
  09Z (every second point) and NOAA AOML geostrophic currents for 10 and 11 Feb
  00Z (two daily steps, so the 09Z view time falls within the first), both as
  NetCDF-3 subsets from ERDDAP. Isotherms on. The Gulf Stream's edge shows as
  closely spaced bands, with the current arrows along it.

### W3 · Freezing spray and air temperature
- Kodiak Island and Shelikof Strait (54.6–60.6 N, 160–147.5 W) over the band
  2/3 NOAA ENCs for Alaska: GFS 2025-12-15 00Z analysis (UGRD/VGRD 10 m, TMP
  2 m and surface, LAND, PRMSL), cut by byte range. Air temperature isotherms
  on. The date was picked by rendering candidate winter runs with
  `s100 render`: an Arctic outbreak off the Alaska Peninsula.

### W4 · Tropical cyclones
- Hurricane Erin's NHC advisory 22 (21Z on 16 Aug 2025), from NHC's GIS
  archive: `al052025_5day_022.zip`, `al052025_fcst_022.zip` and the season's
  `al052025_best_track.zip` side by side in `.cache/nhc/al052025_022/`,
  opened through the 5-day zip. Over the NOAA ENCs for Puerto Rico and the
  Virgin Islands, which are band 3 only, draw from about 1:1 400 000 in and end
  near 19° N. So the view is centred at 19.3 N, 65.0 W at 1:1 400 000, with the
  wind radii reaching over the charted coast. Clock pinned an hour after the
  advisory; the view time three hours on, so the storm is drawn between forecast
  points (est.). No Timeline panel: it halves the map, and the charts then stop
  drawing.

### W5 · Surface analysis
- WPC's high-resolution coded surface analysis (ASUS02) valid 00Z on 28 Oct
  2025, from the Iowa Environmental Mesonet's NWS text archive (`pil=CODSUS`),
  with the GFS 2025-10-28 00Z analysis isobars (PRMSL), over the band 2/3 NOAA
  ENCs for FL, GA, SC and NC (29.6–36.4 N, 82.2–71.8 W): the low off South
  Carolina and its cold front running out to sea. A wider East Coast frame
  showed the fronts better but is too small a scale for the charts to draw.
  Clock pinned an hour after the analysis.

### W6 · Weather on a route
- Charleston to the Chesapeake Bay entrance (7 waypoints offshore of Cape
  Hatteras) at 12 kn, 9 m draft, departing 12Z on 20 Aug 2025 as Hurricane Erin
  passed offshore, over the band 2/3 NOAA ENCs for SC, NC and VA. GFS 10 m wind
  and PRMSL and GFS-Wave HTSGW/PERPW/DIRPW from the 2025-08-20 12Z run, f000–f036
  every 3 h, appended into one file each. Erin's advisory 36 (09Z on 20 Aug),
  the latest before departure, is loaded too. Route weather limits 25 kn and
  3.5 m, and the tropical cyclone settings at their defaults (34 kt, closest
  approach on, Must review inside 50 kt), all via `set_route_weather_settings`.
  Check route on, the findings list on its Weather filter, the strongest
  cyclone radius finding selected ("Inside the 34 kt radius", legs 4 → 6 off
  Cape Hatteras, with the closest-approach line to Erin at that ETA), the
  Clearance dock and map legend closed.
- Why 12Z: departing at 00Z, the route passes Hatteras before Erin's 34 kt
  radius gets there (closest 261 NM). Probed with `s100 route check` over
  advisories 34–38 and departures 00Z–18Z; 12Z with advisory 36 is the first
  departure whose route enters the radius on the advisory it would have used.

### W7 · Weather sources (mini)
- The Library with its weather sources added (`noaa-aws-gfs`, `noaa-erddap-sst`,
  `noaa-nhc-storms`, `noaa-wpc-surface`), nothing downloaded. Live, like F5: the
  runs listed are the ones on the capture day.

### W8 · Restricted visibility (mini)
- Sea fog off eastern Maine and in the Bay of Fundy (43.4–45.0 N, 69.6–66.4 W):
  GFS VIS from the 2025-06-20 12Z analysis over the band 2/3 NOAA ENCs for MA,
  NH and ME. Map only. Picked by rendering candidate summer mornings with
  `s100 render`; GFS fog is coarse (0.25°), and NOAA's charts end at the Canadian
  border, so the fog over Penobscot Bay and Mount Desert is what shows on chart.

### W9 · Rain and thunderstorms (mini)
- South Florida (24.9–28.5 N, 83.8–79.4 W): GFS PRATE, CAPE and
  PRMSL three hours into the 2025-08-10 18Z run, over the band 2/3 NOAA ENCs for
  Florida, with the Precipitation and Thunderstorm risk switches on. Map only.
  Cloud cover stays off: over this much rain its veil greys the whole view.
---

## D: Developer section

| ID | Asset | Notes |
|---|---|---|
| D1 | Terminal recording: `s100 render` producing a PNG, then the PNG fading in | asciinema-style SVG or a 6 s MP4. Command: `s100 render 102US004MI1CI262227.h5 out.png --palette night -w 2048 -h 1536`. |
| D2 | MCP clip: an agent driving the viewer | **Done (2026-10-03).** Recipe `D2`: real MCP calls (create_route, append_waypoint ×6, sample_coverage_along on S-102, which finds the 0.5 m West Point shoal, move_waypoint ×2, re-check gives 11.1 m least depth), window frames composed with a transcript panel (SkiaSharp) and encoded by ffmpeg to `public/clips/D2.{mp4,webm}` (~20 s, ~640 KB each). It is a scripted demo of real tool calls, not a recording of a live agent session. Needs `ffmpeg` on PATH. |
| D3 | Code snippets | Styled text, not images: the `S100Dataset.Open` facade snippet from the README and a CLI one-liner. |

---

## B: Brand and supporting assets

| ID | Asset | Notes |
|---|---|---|
| B1 | SoundCharts mark + wordmark (SVG, light/dark) | The site uses the viewer's app icon (`src/EncDotNet.S100.Viewer/Branding/icon.svg`). The DocFX docs use it too (`_appLogoPath` in `docfx.json`). |
| B2 | App icon (macOS .icns, Windows .ico, Linux PNGs) | Already exists in `Branding/`. |
| B3 | Favicon set + `apple-touch-icon` | Done: taken from `Branding/` at build time. |
| B4 | Open Graph card, 1200×630 | Done: `og/card.html` (H1 Day crop + wordmark + "S-100 marine charts on your desktop"), rendered to `public/og-card.png` by `og/render.sh [shot]`. Day rather than Night: the Night chart is too dark at feed-thumbnail size. Re-render after recapturing H1. |
| B5 | Platform glyphs for the download buttons (macOS / Windows / Linux) | Optional. The button already picks the visitor's platform. |
| B6 | Data attribution strip | Text only: NOAA, USACE, UKHO (if ⚖ is cleared), Natural Earth, and the weather providers (NOAA public domain; ECMWF CC BY 4.0, Copernicus Marine and DWD with attribution) in `#weather-notice`. |
| B7 | "Not for navigation" disclaimer | The README doesn't currently say this. The page footer should, and the README probably should too. |

---

## Order of work

1. Licences read (2026-10-03): UKHO and IC-ENC data stay off the site unless written
   permission arrives. Check the IHO `101AA` test dataset's terms for P01.
2. Write the capture script and take H1–H3, P02/P03/P05/P11 and F1/F3/F4/F7. All of
   these use public-domain data and shipped UI.
3. Take F5 now. Take F2 after #710/#711.
4. T1–T4 need an AIS replay (a recorded or synthetic NMEA log); D2 needs a screen recording. F14 and F15 need only shipped UI and NOAA data.
5. Brand assets (B1–B4) can be done alongside all of the above.
