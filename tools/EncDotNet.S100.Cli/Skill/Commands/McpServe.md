#### Agent guidance

`s100 mcp serve` turns this CLI into a Model Context Protocol server over the
**stdio** transport, so an MCP client that spawns this process can work with the
datasets without a GUI. It hosts:

- the read-only S-100 query tools (`list_datasets`, `describe_feature`,
  `describe_feature_type`, `query_features`, `identify_features`,
  `nearest_features`, `search_features`, `sample`,
  `list_specs`, `list_time_steps`); and
- the mutating session tools (**mutable by default**): `open_dataset`,
  `close_dataset`, `close_all_datasets`, `set_palette`, `set_display_category`,
  `set_display_mode`, `set_catalogue_version`, `set_chart_theme`,
  `set_time_step`, and `render_to_image` (a headless PNG of
  the current state, returned as an MCP image block). These drive an in-process
  headless Skia session — no GUI. `open_dataset` accepts the same file,
  exchange-set and folder paths as the up-front form and adds them to the live
  catalog; and
- the Library tools, the same as the viewer's: `list_known_sources`,
  `list_library_sources`, `query_library_items`, `describe_library_item`,
  `add_library_source`, `refresh_library_source`, `library_action`,
  `remove_library_source`, `set_library_source_options`,
  `await_library_idle`, `list_secom_services` and `set_secom_identity`. Library
  items are opened into the same catalog, so the query tools see them; and
- the fleet tools: `list_fleets`, `upsert_fleet`, `add_fleet_vessel`,
  `get_fleet_status`, `assign_voyage`, `get_voyage_status` and
  `check_fleet_risks`. Start with `--fleet <file>` and `--fleet-source
  <source>` to follow a fleet over AIS, and `--fleet-routes <folder>` to put its
  vessels on their routes. Without `--fleet-source` no vessel is ever live.
  Changes last until the server stops.

Datasets to open up front: one positional dataset, exchange set or plain folder
of datasets (searched recursively), repeated `--layer` values or `--layers-from` lists, and an exchange
set via `--from`/`--exchange-set`, in any combination. None are required: the
server can start empty and open datasets or Library items later. The process is
the session — spawn another `serve` process to serve a different set.

Library sources to add at startup: repeat `--collection` with a local path
(folder, exchange set, `*.s100collection.json` manifest or S-128 catalogue), a
known-source id (as `list_known_sources` lists them) or a catalogue URL. Append
`#choice,choice` to include only some of a catalogue, for example
`--collection noaa-s111#sfbofs`. A source the Library already has is skipped,
so the same command line can be reused with a kept data directory.

The Library keeps its index cache, catalogue cache and downloads in
`--data-dir`. Without it a temporary directory is used and removed on exit, so
nothing is kept between runs. `--collections <collections.json>` uses an
existing Library file, such as the viewer's, and saves changes to it.

A typical collection flow: `add_library_source` (or `--collection`) →
`query_library_items` → `library_action download` → `await_library_idle` →
`sample`.

A typical headless-validation flow: `set_palette` (or `set_time_step`) →
`render_to_image` → inspect the returned PNG.

Configure it as an MCP server with `command: "s100"` and
`args: ["mcp", "serve", "<dataset-or-exchange-set>"]`. Standard output carries
the MCP protocol, so **do not** parse it as text; startup notices, load
warnings, and errors go to standard error. The server runs until the client
disconnects (stdin end-of-file) or it is interrupted. With `--transport http`
standard output is free: the startup banner, endpoint, token notice and
health-check URL go to standard output, and only warnings and errors go to
standard error. Session tools change only
in-memory state (palette, time step, presentation); the Library writes only to
its data directory (and the `--collections` file), and the server never edits
the source datasets.

Known v1 gaps: the viewport auto-fits the loaded datasets (no `set_viewport`
yet), and `set_display_category` updates session state but the headless composite
render does not yet reflect ECDIS category / viewing-group selections.

`set_catalogue_version` (`catalogueVersion`: `latest`, `match` or a bundled
version such as `2.0.0`; `spec` defaults to `S-101`) chooses which bundled
catalogue edition draws the product's charts and reopens them under the same
ids; its result lists each chart's `drawnWith` edition and a `description`
such as `S-101 2.0.0 (made for 2.1.0)`. `--catalogue-version` sets the value at
startup, with the same values as `render`.

`set_chart_theme` (`chartTheme`: `ecdis` or `paper`) switches S-101 and S-57
portrayal between standard ECDIS symbology and the IHO S-4 / INT 1 paper-chart
overlay, reopening open S-101 and S-57 charts under the same ids.
`--chart-theme` sets the starting value at startup, with the same values as
`render`.
