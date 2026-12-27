---
name: viewer-evaluation
description: |
  Procedure for an automated evaluation loop against the Avalonia viewer:
  the s100 CLI launches and isolates it, then its MCP server drives it —
  load datasets, set viewport/palette/display category/time step/own ship,
  await render-idle, capture screenshots and read render stats. USE FOR:
  visually verifying a rendering or portrayal change; reproducing or
  designing integration/regression scenarios; measuring load/render
  performance; capturing reference images; deriving fixtures from real
  datasets; any "does it look/behave right in the viewer?" question,
  including from renderer, Core pipeline or Datasets.SXXX work; checking
  any viewer UI/UX change (panels, menus, keys, layout) on a virtual X
  display (Xvfb) in a Linux container before handing it back. DO NOT USE
  FOR: pure library unit tests, viewer XAML/localization conventions (see
  .claude/rules/viewer.md), or the MCP tool catalogue (docs/mcp-server.md).
---

# Viewer evaluation loop (CLI + MCP)

The viewer hosts an MCP server and a rich CLI so an agent can drive it
**headlessly** to verify behaviour, capture images, and measure
performance — independent of the GUI and the user's settings. Reach for
this whenever a change needs *seeing* or *exercising end-to-end*, not
just unit-testing. The canonical tool reference is
[`docs/mcp-server.md`](../../../docs/mcp-server.md); this skill is the
operating procedure.

> The viewer is a GUI app — there is **no fully headless windowing
> mode**. It still needs a display server (a real desktop, or X11 /
> XWayland / Xvfb in CI). "Headless" here means *agent-driven without a
> human at the keyboard*. On Linux with no desktop (a cloud session, CI),
> Xvfb is that display server: see [Headless on Linux](#headless-on-linux-xvfb).

## Headless on Linux (Xvfb)

**Check every viewer UI/UX change this way before handing it back**, when
you are in a Linux container: a new or changed panel, menu, key, layout,
dialog or overlay, as well as rendering. It takes about a minute from
build to screenshot and catches what view-model tests can't: bindings that
don't update, controls that never show, keys that another handler
swallows, a window that doesn't resize. Leave to the user only what this
can't show (below), and say which parts you didn't see.

```bash
dotnet build -c Release src/EncDotNet.S100.Viewer
S=.claude/skills/viewer-evaluation/scripts
$S/headless-viewer.sh start /tmp/s100-eval      # prints DISPLAY=:99 and the MCP URL
URL=$(cat /tmp/s100-eval/mcp.url)
python3 $S/mcp_call.py $URL open_dataset '{"path":"tests/datasets/S101/S-101/DATASET_FILES/101AA00DS0003.000"}'
python3 $S/mcp_call.py $URL await_render_idle '{"quietPeriodMs":500,"timeoutMs":20000}'
python3 $S/mcp_call.py $URL capture_app_screenshot '{}' /tmp/s100-eval/shot.png
$S/headless-viewer.sh stop /tmp/s100-eval
```

Then read the PNG (the Read tool shows images). `headless-viewer.sh`
starts Xvfb (1600×1000), openbox when installed, and the Release viewer
with `--data-dir`, `--mcp` and `--mcp-test-hooks`, and waits until the UI
answers. Rebuild and `start` again after each code change; `stop` kills
only what `start` launched. `mcp_call.py` is a one-call MCP client that
needs only Python `requests`; pass a path to save an image result.

What to drive, and how:
- **State, not pixels, first.** `list_panels` (`showing` per panel),
  `ui_tree` (each control's automation id, name, state and bounds) and the
  domain tools' results are faster and more exact than reading a
  screenshot. Take a screenshot to see layout, overlap and styling.
- **Controls:** `ui_invoke` / `ui_toggle` / `ui_expand` by automation id
  (`{"id":"Map.PickMode"}`) or by a `ref` from `ui_tree`. On Linux the
  menu bar is in the window: `ui_expand` the **View** item, then
  `ui_invoke` an entry by the `ref` `ui_tree` gives it. Refs change after
  a restart and when popups open: look them up again.
- **Keys and pointer:** `xdotool` sends real input, through the same path
  as a user's (key bindings, tunnel handlers, focus):
  `DISPLAY=:99 xdotool search --name SoundCharts` gives the window,
  `xdotool windowactivate --sync <id>` focuses it, then `xdotool key F11`,
  `key ctrl+m`, `mousemove X Y click 1`. Use it whenever a change is about
  a shortcut: MCP calls bypass key routing entirely.
- **Window state:** `xdotool getwindowgeometry <id>` reports the real size.
  Maximize and full screen need a window manager; without openbox the
  window keeps its size and you can't tell whether the request worked.
- **The whole screen:** `DISPLAY=:99 import -window root shot.png`
  (ImageMagick) shows the screen as a user would, including where the
  window sits. `capture_app_screenshot` shows the window's contents only.

Install what's missing once per container (the Ubuntu mirrors are
allowed): `apt-get install -y xvfb openbox xdotool imagemagick`.

What this can't show — say so, and leave it to a run on a desktop:
macOS and Windows specifics (the macOS menu bar and its key equivalents,
native title bars and snap layouts, system dialogs), HiDPI scaling, GPU
and real-display performance, touch and trackpad gestures, and how a
screen reader actually speaks the UI (`ui_tree` shows what it would read).

## Pick the right tool first
- **Library logic** (parsers, geometry, coverage sampling, display-list
  building): write an **xunit test** in the matching `tests/` project.
  Do not spin up the viewer for something a unit test can pin.
- **Visual / portrayal / end-to-end behaviour** (does the chart layer,
  colour, declutter, project, pan, or re-render correctly?): use this
  loop. Capture the finding, then **back it with a unit test or a
  small synthetic fixture** wherever the root cause lives in a library.

## How to drive it: MCP is the single control surface

**Image capture and all live state changes go over MCP — not CLI
flags.** The CLI's job is to *launch and isolate* the process; once the
window is up, an MCP client loads data, reframes, toggles
palette/category/time-step/own-ship, and captures images. There is
deliberately **no** one-shot "load → screenshot → exit" CLI mode: it
existed once (`--screenshot` / `--exit-after-screenshot` /
`--window-size` / …) but was **removed** because it was unreliable and
duplicated the MCP tools. Do not look for those flags — they are gone.
(There is likewise no MCP *shutdown* tool: when the run is done, stop
the process from the OS with `kill -9 <pid>` — the viewer ignores
SIGTERM.)

The core capture loop is always:

> `open_dataset` → `set_viewport` → `await_render_idle` →
> `render_to_image` (map surface) or `capture_app_screenshot` (whole
> window)

with `set_palette` / `set_display_category` / `set_time_step` /
`set_own_ship` interleaved as the scenario needs, and
`close_all_datasets` when done. Within one running process, reframe with
`set_viewport` rather than relaunching between captures. For a
before/after image diff across a code change you *do* relaunch — build,
launch, run the loop, capture; then rebuild and repeat — driving both
runs to the **same** viewport so the two images are comparable.

The CLI flags that remain are launch-time presets and isolation only:
`--ephemeral` / `--data-dir` (profile/cache isolation), `--mcp*` (enable
+ discover the server), `--bbox` / `--center`+`--zoom` / `--palette` /
`--display-category` / `--time-step` / `--own-ship-*` (preset the
*initial* view — the MCP tools change it thereafter), `--fc` / `--pc`
(catalogue overrides, no MCP counterpart), `--basemap`, and the
logging flags. Follow the procedure below.

### Hand-off to a human for manual GUI testing
When you launch the viewer for the **user** to click through (e.g. to
verify a dialog or interaction), it must outlive your shell session. A
plain `nohup … & disown` from a sync/attached command is killed when the
command's session is torn down — the GUI window dies seconds later.
**Always launch detached** so the process is fully independent:

- Use the `bash` tool with `mode: "async"` **and** `detach: true`. Do
  *not* rely on `& disown` in a sync command for hand-off runs.
- The process survives session shutdown; stop it explicitly with
  `kill -9 <pid>` (never name-based kills) when the user is done.
- Confirm it stayed up (`pgrep -f EncDotNet.S100.Viewer/bin/.*/SoundCharts`) before
  telling the user it's ready.

## Procedure: launch, then drive over MCP

### 1. Build, then launch the binary (not `dotnet run`)
Build `Release` first so the PID you drive/trace is the app itself, not
a `dotnet` host:

```bash
dotnet build -c Release src/EncDotNet.S100.Viewer
mkdir -p /tmp/eval
nohup src/EncDotNet.S100.Viewer/bin/Release/net10.0/<rid>/SoundCharts \
  --data-dir /tmp/eval/data --mcp --mcp-port-file /tmp/eval/mcp.url \
  >/tmp/eval/viewer.log 2>&1 & disown
```

> **Always launch the viewer fully detached.** From the agent's bash
> tool, use `mode: "async"` **with `detach: true`** (this `setsid`-wraps
> the process so it survives the bash session). A plain sync call — even
> with `nohup … & disown` — leaves the viewer parented to the bash
> session, so it gets **reaped the moment that call returns** and the
> window dies on its own with no error in the log. The `nohup …& disown`
> form above is only correct inside an already-detached async shell. When
> done, stop it explicitly with `kill -9 <pid>` (see below).

- `--data-dir <PATH>` → **fully isolated instance**: settings, crash
  markers, and all disk caches are re-rooted under the folder. Point it
  at an empty temp dir for a guaranteed-fresh viewer (no local profile
  or cache is read), and `rm -rf` the folder to dispose of it
  completely. Prefer this over `--ephemeral` for evaluation runs that
  must not be influenced by — or leave traces in — the developer's real
  data. It can also be set via the `S100_DATA_DIR` env var, and you can
  pre-seed the folder to launch with mocked-up settings/caches.
- `--ephemeral` → throwaway settings only (still reads the user's other
  on-disk state); use `--data-dir` when you need a clean cache too.
- `--mcp` enables the server; default `--mcp-port 0` picks a free port.
  Any MCP flag implies `--mcp`. A CLI-driven MCP run **never** persists
  the bound port.
- **Poll `/tmp/eval/mcp.url`** for the endpoint URI (also printed to
  stdout as `[MCP] listening on …`). It appears only once the server is
  listening.
- The app ignores SIGTERM (GUI process). **Stop it with `kill -9
  <pid>`** when done.

### 2. Connect an MCP Streamable-HTTP client
The server speaks **MCP over Streamable HTTP**. Use
`scripts/mcp_call.py URL TOOL '{json args}' [image.png]`: one call per
run, handling the initialize handshake and SSE framing. For manual poking,
`npx @modelcontextprotocol/inspector` (transport: Streamable HTTP) works.

Quirks that bite:
- A dataset id comes back as `{"value":"<id>"}`. Tools like
  `list_time_steps` / `describe_feature` want
  `{"datasetId":{"value":"<id>"}}`, but `close_dataset` wants the
  **bare string** id.
- `open_dataset` on an S-101 **exchange-set folder** may report world
  bounds and not portray; point it at the concrete `.000` cell file and
  supply your own viewport.

### 3. Drive the evaluation loop
Core read-only/mutating tools (full table in `docs/mcp-server.md`):

| Tool | Use |
|---|---|
| `open_dataset {path, spec?}` | Load a cell/tile/exchange-set. Returns bbox + `loadDurationMs`. |
| `list_datasets` | Enumerate loaded datasets + ids. |
| `set_viewport {south,west,north,east}`, `{centerLat,centerLon,zoom}`, *or* `{centerLat,centerLon,scaleDenominator}` | Frame the data (forms are mutually exclusive). Prefer `scaleDenominator` when checking a cell's display band or SCAMIN; the result echoes the scale the live map actually applied. |
| `set_palette {palette}` | Day / Dusk / Night — full re-render. |
| `set_display_category {category}` | DisplayBase / Standard / OtherInformation / All. |
| `set_time_step {index|timestamp}` | S-104 / S-111 / S-411 time-aware datasets. |
| `get_sonar_status` / `sample_sonar_depth {latitude,longitude}` / `list_sonar_findings` | Read-only: the forward-looking sonar's status and swath, the observed depth beside the charted one, and what it found ahead. Turn it on with `set_panel Sonar` and `ui_toggle` (test hooks). |
| `get_live_status` | Read-only — whether the map shows what is happening now (`live`), the reasons on its **Not happening now** label, the operational clock, and every AIS, position and sonar source in use with its kind. |
| `get_own_ship` | Read-only — on/off, source (`simulated`/`ais`), steerBy, position, actual and ordered cog/sog (m/s + knots), engine order, held, turn rate/preset, followed route (leg, next WP, XTE, DTG/TTG) or vessel (mmsi, mode, lost). |
| `set_own_ship {latitude,longitude,cog,sog\|sogKnots\|order,heading,hold,turn,steerBy,routeId,join}` | Position/steer simulated own ship. `order`: stop/dead_slow/slow/half/full. `routeId` (or `steerBy: track` = active route) follows a route by Track; outside the cross-track limit pass `join: nearest\|first_waypoint` or get `join_required`. Fails `own_ship_shadowing` while shadowing. |
| `show_own_ship {visible, atCentre?, centreMap?}` | Turn own ship on/off; `atCentre` puts it held at the view centre, `centreMap` centres the map on it. |
| `helm_vessel {mmsi, mode: start_from\|shadow}` / `release_vessel` | Start from / shadow an AIS vessel (`waiting` until it reports) and let go. |
| `await_render_idle {quietPeriodMs,timeoutMs}` | Block until the live map settles — the harness clock. |
| `render_to_image` | Capture the framebuffer (PNG `ImageContentBlock`) for visual eval / diffing. Map surface only. |
| `capture_app_screenshot` | Capture the **whole app window** (chart + docks/panels/timeline/status bar) as a PNG. Use to *see* non-render UX, e.g. verify `set_panel` opened a panel. |
| `get_render_stats` | Last on-screen paint: `frameDurationMs`, draw calls, per-style breakdown. |
| `close_dataset {id}` / `close_all_datasets` | Unload (retention loops without restarting). |
| `list_panels` | Read-only — enumerate activity panels (left/right/bottom dock tabs) + `available`/`selected`/`dockOpen`/`showing` state. |
| `set_panel {panel, visible?}` | Show/hide a panel by id (`Datasets`, `LayerStack`, `PickReport`, `Timeline`, `OwnShip`, …) to drive & verify non-render UX. |
| `get_timeline_state` | Read-only (with the dock closed the Time HUD shows the same readout at the bottom of the map; `set_panel Timeline` opens the dock) — Timeline mode (`live`/`pinned`), now, view time, coverage gaps, runs, and per layer the sample it draws (null = hidden, no data near the view time). |
| `set_view_time {time, snap?}` | `now`, an ISO-8601 time, or an offset (`+6h`); `snap: exact` (default) can land between samples, unlike `set_time_step`. `await_render_idle` before reading layer times. |
| `step_time {direction, unit?, count?}` / `set_timeline_view {preset|zoom|start,end, inMapView?, showOnline?, layout?}` | Step the Timeline by 10min/1h/6h/1d, driver samples, boundaries or data clusters; change the axis window (presets incl. `in_view`, zoom, custom), the In map view lane filter, Show online (Library data not loaded), and lanes vs strip. `get_timeline_state.lanes` lists what the lanes show, with Library item ids for `library_action`. |
| `set_dataset_state {datasetId, visible?, opacity?}` | Show/hide a loaded dataset (e.g. gridded S-104, which loads hidden). |
| `select_dataset {datasetId, tab?, timeoutMs?}` | Select a dataset's row in the Datasets panel (inspector + on-map validation overlay follow) and pick the inspector tab (`dataset`/`layers`/`validation`). Returns finding counts by severity. Doesn't open the panel: `set_panel Datasets` first, `await_render_idle` before a screenshot. |
| `list_notifications` / `dismiss_notification {id?}` | Read or clear notifications, e.g. before a screenshot. |
| `get_recent_logs {minLevel?, limit?, afterSequence?, search?}` | Read the viewer's recent log messages (the Logs tab) without `--log-file`, e.g. to explain a failed load. |
| `set_test_clock {now?, advance?, freeze?, reset?, rate?}` | Only with `--mcp-test-hooks`: move, freeze or speed up "now" (`now` jumps, `advance` lets time pass) to test Live, ageing forecasts and Expired runs without waiting. |
| `ui_tree {root?, filter?, depth?, maxNodes?}` | Only with `--mcp-test-hooks`: list the UI (windows and open popups) as an accessibility client sees it: each element's `ref`, automation `id`, role, name or visible text, supported actions and their state. Start here for any UI path the domain tools don't cover. `depth` is at most 25; an element marked `more: true` has children past it, so call again with its `ref` as `root` (or start from a nearer `root`, which is also smaller). |
| `ui_invoke` / `ui_set_value` / `ui_toggle` / `ui_select` / `ui_expand` / `ui_collapse` / `ui_focus` / `ui_context_menu` `{id\|ref, within?}` | Only with `--mcp-test-hooks`: click, type, toggle, select, expand, focus or right-click one element, as the user does. Target by automation id (`Datasets.DatasetsTab`, `Library.Filter`, `ActivityBar.Library`…) or by a `ref` from `ui_tree`; scope a per-row id (`Datasets.Row.Remove`) with `within: <row ref>`. Prefer the domain tools (`set_viewport`, `set_view_time`, `set_panel`, `select_dataset`…) when one does the job; use these for everything else. If a control you need has no id, add one to the view (`<View>.<Element>`, see `tests/EncDotNet.S100.Viewer.Tests/README.md`). |
| `list_library_sources` / `query_library_items` / `describe_library_item` / `list_known_sources` | Read the Library as its panel shows it: sources, item states (`online`, `local`, `loaded`, `update`, `expired`, …), what covers a point, details, and the Online Catalogue directory. |
| `add_library_source {knownSourceId|path|url, preview?, choices?, includeAll?, collectionId?, sync?, showOnMap?}` / `refresh_library_source` / `library_action {action, itemIds|filters, dryRun?, maxBytes?}` / `remove_library_source {id, confirm}` / `set_library_source_options {id, sync?, showOnMap?}` / `list_secom_services {product?, probe?}` / `set_secom_identity {path?, password?, clear?}` / `await_library_idle` | Change the Library as its dialogs and buttons do: preview then add a source, refresh, load / download / update / cancel items (dry run first for downloads), remove, and wait for indexing and downloads. |

**Canonical visual-eval loop:**
`open_dataset` → `set_viewport` → `await_render_idle` →
`render_to_image` → inspect the image → adjust code/params → repeat.
Always `await_render_idle` **before** `render_to_image` or
`get_render_stats`, or you race the paint pass.

**Performance loop:** `open_dataset` (read `loadDurationMs`) →
`set_viewport` → `await_render_idle` (cold) → `await_render_idle` (warm)
→ toggle `set_palette`/`set_time_step` N times, timing each round-trip;
read `get_render_stats` for per-style cost. Palette/display/time-step
wall time is dominated by fixed settle latency — to attribute CPU,
profile with `dotnet-trace collect -p <viewer-pid>` (default profile;
attach the `…/<rid>/SoundCharts` PID, not a `dotnet` host).
See the cartography skill for the rendering cost model.

## Turning a finding into a test
- Reproduce the issue in the loop, then isolate the **smallest dataset
  and viewport** that triggers it.
- If the cause is in a library (display-list build, geometry,
  simplification, coverage sampling): add an **xunit** test there with a
  synthetic fixture under `tests/datasets/…`. Gate fixtures that need
  real ENC/HDF5 data with `Assert.SkipUnless(...)` (xunit v3) so CI
  passes without them.
- If it is panel / dialog / control behaviour (clicks, selection, keyboard,
  what a view shows for a given state): add an `[AvaloniaFact]` view test in
  `tests/EncDotNet.S100.Viewer.Tests` that drives the real view through
  `ViewHost`, finding controls by automation id. See that project's README.
- If it is genuinely render-output behaviour, keep a documented
  repro recipe (dataset path + flags + expected image) in the
  session-state notes — **not** a committed binary screenshot.

## Hygiene (do not commit)
- `scripts/` holds the launcher and MCP client, and is committed: improve
  them there rather than writing a throwaway copy.
- Real-world datasets for manual runs live under
  `~/Downloads/Complete S10X datasets` (S-101/102/104/111 trial cells).
  **Never commit** dataset files, captured images or traces.
- If you add a temporary env-gated `Stopwatch`/timing switch (e.g.
  `S100_*_TIMING=1`) to attribute a stage, **remove it before
  committing** — no diagnostic env switches in shipped code.
- Always `kill -9` the launched viewer when the loop ends
  (`headless-viewer.sh stop`); do not leave orphaned GUI processes or bound
  MCP ports behind.
