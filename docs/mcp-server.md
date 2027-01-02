# MCP server

EncDotNet.S100 exposes its datasets to AI agents through a Model Context
Protocol (MCP) server. Agents such as `mcp-inspector`, Claude Desktop or an IDE
assistant can list datasets, query features, sample coverages and render
images.

Two hosts run the server:

| Host | Transport | Datasets | Tools |
|---|---|---|---|
| SoundCharts | Streamable HTTP on the loopback address | The datasets loaded in the app | All the tools on this page, except where marked |
| `s100 mcp serve` | Standard input and output, or Streamable HTTP with `--transport http` | The datasets you name when you start it, plus any `open_dataset` adds | The [query tools](#query-tools) and [session tools](#session-tools); over HTTP, `open_dataset`, the close tools and the Library edit tools only with `--allow-changes` |

To host the tools in your own application, see the
[EncDotNet.S100.Mcp README](../src/EncDotNet.S100.Mcp/README.md).

## Turn on the server in SoundCharts

The server is off by default. When it's on, it listens on `127.0.0.1` only and
has no authentication; see [Security](#security).

1. Choose **Settings** (the gear icon in the activity bar), then
   **Integrations**.
2. Under **MCP Server**, turn on **Enable MCP server**.
3. Optionally set **Port**. Leave it at `0`, the default, to let the system pick
   a free port. **Reset to auto** forgets a saved port.

The status bar shows `MCP :<port> · <n> clients` while the server is
listening. Hover over it to see the endpoint URI to give your agent.

To stop the server, turn off **Enable MCP server**. The status bar indicator
disappears and the port is released.

If the port is already in use, SoundCharts shows **MCP server port
unavailable**, and the server stays off until you choose a free port. Choose
**Find another port**, or set the port to `0`.

### Start the server from the command line

For scripted runs, an agent can start SoundCharts with the server on, without
opening Settings and without changing the saved settings:

```bash
dotnet run --project src/EncDotNet.S100.Viewer -- --ephemeral --mcp --mcp-port-file /tmp/run/mcp.url path/to/dataset.h5
```

| Option | Description |
|---|---|
| `--mcp` | Starts the server for this run, whatever the saved setting is. |
| `--mcp-port <port>` | The port. `0`, the default, picks a free port. Implies `--mcp`. |
| `--mcp-bind <address>` | The address to listen on. Keep the loopback address unless you have a reason to change it; see [Security](#security). Implies `--mcp`. |
| `--mcp-port-file <path>` | Writes the endpoint URI to this file once the server is listening, so an agent can find a port the system picked. Implies `--mcp`. |
| `--mcp-test-hooks` | Also registers the [test tools](#test-tools). Implies `--mcp`. It's never saved, so turning on the server in Settings never adds these tools. |
| `--mcp-toolsets <names>` | Serves only these [toolsets](#choose-toolsets) for this run, comma-separated, such as `route-planning` or `query,routes,tides`. Implies `--mcp`. It's never saved, and overrides the toolsets chosen in Settings. |

SoundCharts also prints the endpoint to standard output as
`[MCP] listening on <uri>`.

A run started this way never saves the port to `settings.json`. To keep your
own settings untouched, and to let parallel runs avoid each other, add
`--ephemeral` (throwaway settings), `--settings <path>` (another settings file)
or `--data-dir <path>` (settings and all disk caches under one folder, the most
isolated option).

A run started with any `--mcp` option, or with `--ephemeral`, skips crash
detection, so killing it never makes the next run show the **Viewer recovered
from an unexpected shutdown** notification and tests don't need to call
`dismiss_notification` for it. For other scripted runs, add
`--no-crash-notice`.

The **Automation / agent control** section of the
[viewer guide](../src/EncDotNet.S100.Viewer/README.md#automation--agent-control)
lists the other startup options, such as viewport, palette, time step and
logging, and walks through an agent session.

## Run the headless server

`s100 mcp serve` serves a fixed set of datasets over standard input and output,
with no app running. Configure your MCP client to start it, for example:

```json
{
  "command": "s100",
  "args": ["mcp", "serve", "path/to/exchange-set.zip"]
}
```

The exact shape of the configuration depends on your client. For the input
forms and options, see [`mcp serve`](cli.md#mcp-serve).

To run it as a service that clients connect to, possibly from other
computers, pass `--transport http`. It then listens at
`http://127.0.0.1:8300/mcp`, with a bearer token on any address other than
loopback. See [MCP over HTTP](cli.md#mcp-over-http). To run it in a
container, see [Give an agent the MCP tools](docker.md#give-an-agent-the-mcp-tools).

## Connect with mcp-inspector

1. Start the inspector:

   ```bash
   npx @modelcontextprotocol/inspector
   ```

2. Set the transport to **Streamable HTTP**.
3. Paste the endpoint from the SoundCharts status bar, for example
   `http://127.0.0.1:54321/`, and connect.

The inspector lists the tools described below. If no datasets show up, load
some in SoundCharts first: the server only sees what's loaded. If the agent
can't connect, check the endpoint again. With port `0`, the port changes each
time the server restarts.

## Choose toolsets

Every tool's name, description and arguments sit in an agent's context before
it does anything, so a server that offers every tool leaves less room for the
task. Each tool belongs to one toolset; serve only the toolsets the task needs.

- **SoundCharts:** choose **Settings**, then **Integrations**, and turn the
  toolsets on or off under **Toolsets**. A change restarts a running server,
  so connected agents reconnect. For one run, start SoundCharts with
  `--mcp-toolsets`.
- **`s100 mcp serve`:** pass `--toolsets`, such as
  `s100 mcp serve charts/ --toolsets route-planning`.

Both take toolset names and profiles, comma-separated, or `all` (the default).

The sizes are the `tools/list` reply each toolset adds, measured in November
2026, at about four characters to a token. They change as tools are added and
edited.

| Toolset | What its tools do | SoundCharts | `s100 mcp serve` |
|---|---|---|---|
| `query` | Read the loaded datasets: list, describe, find, identify, query, search and sample | 11 tools, ~7,700 tokens | 11 tools, ~7,700 tokens |
| `datasets` | Open and close datasets by path, and add live data sources | 3 tools, ~400 tokens | 5 tools, ~800 tokens |
| `presentation` | Palette, chart theme, display category and mode, catalogue edition, time step, viewport and render to an image | 6 tools, ~1,200 tokens | 8 tools, ~2,100 tokens |
| `routes` | Check and plan routes and map where a boat can go; in SoundCharts, also create, edit, import and export them | 24 tools, ~10,200 tokens | 3 tools, ~4,600 tokens |
| `passage` | Check mode, departure, findings, clearance and route weather settings | 12 tools, ~2,900 tokens | none |
| `tides` | Tide and current stations and their predictions | 4 tools, ~2,100 tokens | 4 tools, ~2,100 tokens |
| `library` | The Library: sources, items, downloads and SECOM services | 12 tools, ~4,300 tokens | 12 tools, ~4,300 tokens |
| `warnings` | The navigational warnings panel and display | 9 tools, ~2,300 tokens | none |
| `watch` | The shore watch and chart compliance: watch areas, encounters, reports, anchored vessels, vessel tags, compliance zones and violations | 10 tools, ~2,800 tokens | 3 tools, ~900 tokens |
| `fleet` | Fleets of vessels: their AIS status, their voyages and what lies ahead of them | 7 tools, ~1,800 tokens | 7 tools, ~1,800 tokens |
| `display` | Weather, bathymetry, AML and tide display, depth basis, display combinations, the legend and the chart reference | 15 tools, ~3,800 tokens | none |
| `map` | Viewport, pick, timeline, dataset state, notifications, own ship, live sonar, measure, range/bearing and the cross section shown | 21 tools, ~6,300 tokens | none |
| `ui` | Panels and app screenshots; with `--mcp-test-hooks`, the [test tools](#test-tools) too | 13 tools with test hooks, ~4,200 tokens | none |
| `diagnostics` | Render and performance diagnostics and recent logs | 7 tools, ~1,700 tokens | none |
| `all` | Every toolset | 155 tools with test hooks, ~51,200 tokens | 53 tools, ~23,000 tokens |

Profiles name a set of toolsets for a kind of task:

| Profile | Toolsets | SoundCharts | `s100 mcp serve` |
|---|---|---|---|
| `route-planning` | `query`, `datasets`, `routes`, `passage`, `tides` | 55 tools, ~21,800 tokens | 24 tools, ~14,500 tokens |
| `visual-check` | `query`, `datasets`, `presentation`, `display`, `map`, `ui` | 66 tools, ~21,400 tokens | 24 tools, ~8,900 tokens |

Over HTTP, `s100 mcp serve` still leaves out the tools that open datasets by
path, change the Library or a fleet, or read a route file unless you pass `--allow-changes`, whatever the
toolsets.

## Field conventions

Every tool follows the same conventions in the JSON it returns, so agents don't
need to look up units, axes or casing field by field. A field that differs says
so in its description.

| Concern | Convention |
|---|---|
| Coordinate reference system | WGS-84 (EPSG:4326). |
| Coordinate values | Decimal degrees. Latitude `-90..+90`; longitude `-180..+180`. |
| Positions you pass | A single position is two arguments, `latitude` and `longitude` (`centerLatitude`/`centerLongitude` for a centre). A position inside a value is `{"latitude": …, "longitude": …}` or a `[lat, lon]` pair, and a list of positions is `[[lat, lon], …]`. Tools that took `lat`/`lon` (the route tools, `set_own_ship`, the Library queries, the measure and range/bearing points) or `centerLat`/`centerLon` (SoundCharts' `set_viewport`) still accept those names. |
| Bounding boxes | Four labelled values, `southLatitude`, `westLongitude`, `northLatitude`, `eastLongitude`, never a bare pair. |
| Times | UTC, ISO 8601. Time intervals include both ends. |
| Distances | Metres. |
| Depths | Metres, positive down, as in S-102. |
| Water levels | Metres, positive up, as in S-104. |
| Current speeds | S-111 encodes `surfaceCurrentSpeed` in knots in every data coding format. Samples report both `speedKnots`, as encoded, and `speedMetresPerSecond` (`kn × 0.514444`). |
| Bearings | Degrees clockwise from true north, `0..360`. |
| Weather directions | GRIB2 and NetCDF wind and wave directions are the direction the wind or waves come from, in degrees clockwise from true north. S-111 currents are the direction they flow toward. |
| Property names | Lower camelCase in every tool. |
| Discriminated unions | A `$kind` string names the variant, for example `"depth"`, `"water_level"`, `"water_level_station"`, `"surface_current"`, `"surface_current_station"` or `"fields"`. |
| Errors | `isError = true` with the payload `{ code, message, details }`. `code` is the stable value to switch on, `message` is for people, and `details` carries the error's typed members. |
| Dataset identifiers | A `datasetId` is a plain string in both directions, for example `"id": "synth-warn-1"`, so an id from one tool's output goes straight into another tool's input. The older `{"value":"…"}` wrapper is still accepted as input. |

Every property of a tool request, result or error has a one-sentence
description of its unit, CRS and meaning.

Every `spec` argument accepts a string (`"S-101"` or `"S-124/1.5.0"`; the
edition is optional) or the object that tools return,
`{"name":…,"edition":{"major":…,"minor":…,"clarification":…}}`, so you can pass
a result's `spec` straight into the next call. In the object form `edition` is
optional, and an all-zero edition means any edition. Any other shape returns an
`invalid_argument` error that names `spec`.

### Datasets that haven't been read

SoundCharts reads the cells of an exchange set of more than 50 cells only when
a map shows them or a tool needs them. These tools read the cells they need
before they answer, so the answer doesn't depend on where the map has been:

| Tools | What they read |
|---|---|
| `check_route`, `repair_route`, `sample` along a `polyline`, `sample_cross_section` | The cells along the line |
| `plan_route`, `repair_route` | A box round the stops of each leg, made larger while the search needs it |
| `get_navigability_grid`, `add_watch_area` | The box or area given |
| `sample`, `identify_features` at a point | The cells at the point, or within `searchRadiusMeters` or `radiusMeters` |
| `query_features`, `search_features`, `list_datasets` with an area | The cells in the area |
| `nearest_features` | The cells within `maxDistanceMeters`, or without it, out to 80 km until there are `limit` features |

Where a water level or current is wanted, they also read the stations whose
values reach the place and the charts between.

`datasetsNotRead` has the `count` of datasets an answer lacks and the `names` of
up to 20 of them; it's null when there are none. `check_route` gives the finding
`data.datasets_not_read` instead. A dataset is missing when it couldn't be
opened, or when the request needed more than 400 cells; ask about a smaller
area. Treat the water those datasets cover as unknown.

`query_features`, `search_features` and `list_datasets` without an area read
nothing. They answer from the datasets read so far, and `datasetsNotRead` counts
the rest. `nearest_features` does the same beyond 80 km, and without
`maxDistanceMeters` its `totalMatched` counts only the datasets read.

### Language of the output

Tools answer in English, whatever language SoundCharts or your system uses. An
error keeps its `code`, and its [error code](error-codes.md) such as `SND1001`
when it has one, next to the English text. Choices you pass, such as the labels
in an `add_library_source` preview or the `findRow` label of `set_legend`, are
the English ones a tool returned.

These show the language SoundCharts is displayed in instead:

| What | Why |
|---|---|
| `ui_tree` and the other `ui_*` tools | They report and find the controls on screen. Use a control's `id`, which is the same in every language. |
| `list_notifications` | It returns the notifications as they're shown. Each one's `errorCode` is the same in every language. |
| `capture_app_screenshot`, `render_to_image` and other images | They're pictures of the app. |
| Names SoundCharts gives your own data, such as a new watch area, a copied route or an added Library source | They're saved as the name you see in SoundCharts. Pass a name to choose it. |

Official catalogue names, warning texts and the names in your data stay in their
own language. Numbers, dates and times inside a display text, such as `0.5 m`,
follow your system's region. Use the numeric fields for calculations.

## MCP tools

The **Changes state** column says whether a tool changes the host's state:
loaded datasets, the view, the time, routes, panels or the Library. Tools
marked "No" are safe to call at any time. None of the tools edit source
datasets or write arbitrary files.

### Query tools

Both hosts provide these tools.

| Tool | Changes state | What it does |
|---|---|---|
| `list_datasets` | No | Summarises every loaded dataset. Each entry's `spec` is the dataset's product: an S-57 cell reports `S-57`, with its real cell bounds, even though it's translated to and queried through the S-101 model. The vector query tools (`identify_features`, `query_features`, `search_features` and others) work on S-57 cells too. Filter by `spec`, and by place: `latitude` and `longitude` keep the datasets whose declared bounding box contains the point, and a spatial `query` (a box, polygon or polyline; the shapes `query_features` takes) keeps those whose bounding box intersects it. It checks bounding boxes only, not per-cell coverage or no-data masks; to find the features at a point, use `identify_features`. Paged. In SoundCharts each entry has `shownIn`, the ids of the maps it's visible in, in reading order (empty when it's hidden in every map; see [Split map tools](#split-map-tools)); `s100 mcp serve` has no maps and leaves it out. |
| `list_specs` | No | Lists the product specifications the host can read: every product in its product registry, with how many datasets of each are loaded and `capabilities` (`canQueryFeatures`, `canDescribeFeature`, `canSampleCoverage`, `canListTimeSteps`). `isS100` is `false` for a product that isn't S-100: the weather formats `GRIB2`, `NetCDF` and `CAP`, which aren't for navigation. A product whose specification defines no portrayal carries a `portrayalNote`: S-104 has `"SoundCharts portrayal: S-104 Ed 2.0.0 defines no symbology"`, because its station gauges and surface isolines are SoundCharts' own ([S-104 portrayal](../src/EncDotNet.S100.Datasets.S104/README.md#portrayal)), and the weather formats have `"SoundCharts portrayal: GRIB2 defines no symbology"`, `"… NetCDF-CF …"` and `"… CAP 1.2 …"`. GRIB2 and NetCDF can be sampled and have time steps; CAP has time steps and its warning areas are features, but there's no coverage to sample. |
| `list_time_steps` | No | Lists the time steps of a dataset by `datasetId`, ascending, with `firstTime`, `lastTime` and the `cadence` when the steps are evenly spaced: S-104 and S-111 samples, the valid times of a GRIB2 or NetCDF grid, and for CAP warnings the times warnings start and the tick after each ends. S-102 has no time axis and returns no steps; other products return `not_supported_yet`. |
| `identify_features` | No | Identifies the vector features at a point, as an ECDIS cursor pick does, ranked most specific first: points before curves before areas, and within a primitive the smaller or nearer feature first. Areas must contain the point (holes count); points and curves match within `radiusMeters` (default 50). Works for every vector product, including S-101. `longitude` can be anywhere in `[-540, 540]`: data kept in a 0…360 or other continuous frame, such as the NWS Alaska S-411 (175°E to 225°E), matches at its own longitude and one world east or west (210 and −150 find the same feature). CAP weather warnings (`spec` `CAP`) answer too: each area is a surface of type `CapWarningArea`. Time-dependent products return only what's drawn at a time: S-412 and CAP warnings in force then, the surface analysis valid then and a tropical cyclone's position then. Pass `time` (ISO-8601, UTC) to choose the time. Without it, SoundCharts uses its map's view time and also leaves out the S-124 parts the map hides, so the result matches what's on screen; a headless host (`s100 mcp serve`) returns every warning that isn't superseded or cancelled and the first analysis. Each match reports the dataset id, spec, feature id and type, primitive, bounds, `containment` (`inside` or `near`) and approximate `distanceMeters`. `maxResults` (default 20) caps the list and sets `truncated`. For S-101 features with a `fileReference`, `TXTDSC` or `NTXTDS` attribute, each match also reports `referencedTexts`: the name and content of the text files from the dataset's exchange set. NATO Additional Military Layers (AML) cells answer whether or not they're drawn, without their meta features (`M_COVR`, `m_clas` and so on). Each AML match also reports what Object Information shows: `featureTypeName` from the cell's catalogue, `attributes` (each with `code`, catalogue `name`, decoded `value`, `rawValue`, and `mark` `"AML"` on an attribute AML adds to a standard S-57 class, listed after the standard ones), and `aml` with the `tag`, `product`, `productName`, `cell`, `protectiveMarking`, `classKind` (`aml` or `standard`), `drawn` and, when it isn't drawn, the `note` "Not drawn. Picked from its position.". A feature with Object Information content that isn't attribute rows also reports `sections`: each has a `kind` (such as `ice.egg-code` for the WMO egg code of an S-411 sea-ice or lake-ice area), a `description`, its `rows` (`code`, `name`, `value`, `rawValue`) and its typed `data`. `pick_features` returns the same fields. Each match has `depth`, the feature's depth values as numbers in metres where it has any, named as `sample`'s depth result names them: `depthRangeMinimumMeters` (DRVAL1), `depthRangeMaximumMeters` (DRVAL2), `valueOfSoundingMeters` (VALSOU) and the `waterLevelEffect` code (WATLEV). `includeAttributes: true` adds `attributes`, every attribute as encoded (`code` and `rawValue`; a complex attribute's parts as `complex.sub`); use `describe_feature` for decoded values and geometry. In SoundCharts with its map split, `map` (an id from `list_maps`) names the map whose draw state to follow; without it, the active map. `s100 mcp serve` has one map and returns `map_not_found` for any `map`. |
| `describe_feature` | No | Returns the spec, feature type, attributes and, for S-101, resolved geometry for a feature id in a dataset. Numeric attributes whose feature catalogue declares a unit, such as `depthRangeMinimumValue` or `valueOfSounding`, carry `unit` (for example `"m"`) and `unitName` (`"metre"`); the sounding `depths` in an S-101 `geometry` block carry `depthUnit` (`"metres"`). Supported: S-101, S-401 and S-57 cells (RCID; the result has a `geometry` block with primitive, bounding box and coordinates); S-102 (`BathymetryCoverage[.01]`; `boundingBox` is in WGS-84 degrees, while `gridMetadata` and `nativeExtent` stay in the grid's native CRS, such as metres for a UTM tile); S-104 and S-111 (`WaterLevel` or `SurfaceCurrent[.NN][.Group_KKK]`, or a bare station identifier); S-124 (`gml:id`); S-129 (`gml:id` of a plan, plan area, control point or non-navigable area); S-412 weather warnings (`gml:id`; the result adds a `warning` block with the `kind`, the `threshold`, `beaufortForce`, `iceAccretionRate` and `sourceOfIcing` as a `code` and the feature catalogue's `label`, the `messages` and `maximumWindSpeed` in each language, `validFrom`, `validTo`, `cancellationDate`, `inForceUntil`, `issuedAt`, `nextUpdateDateTime` and the `dataProvider`); and CAP warning areas (the feature id from `identify_features`; the attributes are the pick report's: `notice`, `headline`, `event`, `severity`, `urgency`, `certainty`, `onset` or `effective`, `expires`, `ends`, `sent`, `sender`, `areaDesc`, `zones`, `msgType`, `description`, `instruction`, `identifier`, each when the alert has it). For S-104 and CAP the result has the same `portrayalNote` as `list_specs`. A feature with Object Information content that isn't attribute rows, such as the egg code of an S-411 sea-ice area, also has `sections`, as `identify_features` reports them. An S-101 area, line or sounding group's coordinates can run to hundreds of kilobytes: `includeGeometry: false` keeps the geometry's `primitive` and `boundingBox` and gives `coordinateCount` and `interiorRingCount` (with `coordinatesOmitted: true`) instead. For only depths or attribute values, the `depth` and `includeAttributes` of `identify_features`, `query_features` and `nearest_features` are smaller still. |
| `describe_feature_type` | No | Describes a spec's bundled feature catalogue (ISO 19110, S-100 Part 5). With only `spec` (for example `S-101` or `S-124/1.5.0`), lists every feature type with its attribute count. Add `featureType` (code, name or alias) to get that type's attributes: value type, whether mandatory or repeatable, and listed values (`includeListedValues=false` omits large enumerations). Use it to build attribute filters without a loaded dataset. Casing and an edition suffix in `spec` are accepted, and the edition is ignored. A spec with no bundled catalogue returns `feature_catalogue_not_available`, whose `details.acceptedSpecs` lists the specs that have one. |
| `query_features` | No | Returns features whose geometry intersects a spatial query, from every GML vector product and from S-101 and S-401. Intersection uses bounding boxes by default; `precise=true` tests the full geometry, with point-in-polygon containment for areas (holes count) and real segment crossings, for questions such as "which features does this route leg cross?". For S-101, `featureType` matches the acronym (for example `LIGHTS` or `BOYLAT`) and each `featureId` is the record's decimal RCID. `attributes` filters on values: a code-to-value map for equality (`{"categoryOfLateralMark":"1"}`), or an array of predicates (`[{"attribute":"valueOfDepth","op":"ge","value":"10"},{"attribute":"objectName","op":"exists"}]`). Operators are `exists`, `notExists`, `eq`, `ne`, `contains`, `startsWith`, `gt`, `ge`, `lt` and `le`, combined with AND. The result's `typeBreakdown` counts every match by feature type, across all pages, so you can size a result before paging. The optional `times` filter compares a feature's `fixedDateRange` and `periodicDateRange` with the window only; it doesn't apply cancellation dates, supersession or the S-124 not-yet-in-force setting. To find what's drawn at a time, use `identify_features` with `time`. Each match has `depth`, the feature's depth values as numbers in metres where it has any, named as `sample`'s depth result names them: `depthRangeMinimumMeters` (DRVAL1), `depthRangeMaximumMeters` (DRVAL2), `valueOfSoundingMeters` (VALSOU) and the `waterLevelEffect` code (WATLEV). `includeAttributes: true` adds `attributes`, every attribute as encoded (`code` and `rawValue`; a complex attribute's parts as `complex.sub`); use `describe_feature` for decoded values and geometry. For a point, `latitude` and `longitude` can stand in for `query`. `countOnly: true` counts instead, to answer "what's in this cell?" before you have any ids: no feature rows, and `counts`, one per dataset and feature type with `count` and `withGeometry` (how many have geometry), plus `datasetCount`. The same filters apply, and `query` can be left out to count every feature, those without geometry included. |
| `nearest_features` | No | Ranks vector features by true distance from a point, for questions such as "nearest light to my position?" or "is this point inside a restricted area?". An area that contains the point is returned at `distanceMeters` 0 with `containment` `inside`. Every other feature reports the distance to the nearest point on its geometry (on a segment, not only a vertex) and `bearingDegrees` toward it. Works for every vector product, including S-101. Filters: `spec`, `datasetId`, `featureType` and `maxDistanceMeters`. `limit` (default 10) caps the list and sets `truncated`. Each match has `depth`, the feature's depth values as numbers in metres where it has any, named as `sample`'s depth result names them: `depthRangeMinimumMeters` (DRVAL1), `depthRangeMaximumMeters` (DRVAL2), `valueOfSoundingMeters` (VALSOU) and the `waterLevelEffect` code (WATLEV). `includeAttributes: true` adds `attributes`, every attribute as encoded (`code` and `rawValue`; a complex attribute's parts as `complex.sub`); use `describe_feature` for decoded values and geometry. |
| `search_features` | No | Finds vector features by name. Searches the `OBJNAM`, `NOBJNM` and `objectName` attributes (including S-101) and the `name` and `displayName` of the repeatable `featureName` complex attribute (GML products). Matches case-insensitive substrings by default; `exact` matches whole names and `caseSensitive` matches case. Scope with `spec`, `datasetId` and a spatial `query`. Overlapping chart cells of different usage bands each chart the same object, so a search returns one hit per cell. Set `finestOnly` to keep a chart-cell hit (S-101, S-401 or S-57) only where its cell is in the finest band at the feature's position, ranked as `check_route` ranks cells; cells of the same scale are peers and both copies stay. Each match reports `matchedName` and `matchedAttribute`. Paged. |
| `sample` | No | Samples a `quantity` at a point (`latitude`, `longitude`) or along a `polyline`. `depth` is charted depth by the route check's rule: S-102 first, otherwise the finest overlapping S-101, S-401 or translated S-57 cell's dredged area, depth area or nearest sounding (within 250 m). The result has `waterMask` (`water`, `land` or `uncharted`) and `depth` with its `kind` (`bathymetry`, `dredged_area`, `depth_area` or `sounding`), `datasetId`, `featureId` (for `describe_feature`) or S-102 `gridCell`, an area's `depthRangeMinimumMeters` and `depthRangeMaximumMeters`, `verticalDatum` and `lowConfidence`; `depth` is `null` where nothing charts one. With a `time`, it adds `waterLevel` (S-104, otherwise a tide prediction where the host has them on; `status` `applied`, `datum_mismatch`, `no_coverage`, `before_start`, `after_end` or `no_data`) and `availableDepthMeters`, the depth plus the water level where it applies, as `check_route` computes clearance. `water_level` (S-104), `current` (S-111) and `weather` (a GRIB2 or NetCDF grid) sample the nearest grid cell or station: `time` (or a `times` envelope) picks the nearest time step of a dataset whose range contains it, and a time outside every covering dataset's range returns `time_out_of_range` by default; see [Times outside the data](#times-outside-the-data). Without a time, SoundCharts samples water level, current and weather at its map's view time, and with the map split `map` (an id from `list_maps`) names the map whose time to use (without it, the active map); `s100 mcp serve` takes the first time step and returns `map_not_found` for any `map`. Depth without a time stays charted only. A grid, or any other coverage product whose processor can be sampled, answers with a `value` of `$kind` `"fields"`: a `fields` list in which each entry has a `name`, the `quantity` it measures (such as `significant_wave_height` or `wind_speed`), its `unit` (such as `m` or `kn`) and its `value`, with a `period` (`start`, `end` and `statistic`, such as `accumulation`) when the value is a total or maximum over a time interval, plus the `sampleTime` and the cell or station read. A grid's fields are its parameters at the nearest grid point, such as `wave.hs` (m), `wave.period` (s), `wave.dir` (deg), `wind.u` and `wind.v` (m/s), `wind.speed` (m/s) and `wind.speed.kn` (kn), `wind.from_direction` (deg) and `pressure.msl`; wind speed and direction are worked out from U and V when the file has only those. `spec` pins one product (`S-102` for depth reads the bathymetry only); with a `spec`, `quantity` can be left out. A `polyline` returns `samples` in order, each with `legIndex`, `vertexIndex` (`null` between vertices), `distanceMeters` and its `result` (or `depth`), or an `error` (`code`, `message`) where that point has no value; `spacingMeters` adds points between the vertices along each rhumb-line leg, up to 2,000 samples. For depth, `shoalest` names the shallowest sample, by available depth when a time is given. When no point has a value because of the requested time, the call returns `time_out_of_range`. For depth at a point, `minDepthMeters` (with optional `clearanceMeters`, default 0, and `searchRadiusMeters`, default 5,000 and at most 20,000; it looks within 500 m on 5 m cells first, then widens on coarser ones) also checks whether the point is navigable: charted water at least that deep, with no danger in it and that much room from land, shoal water, dangers and uncharted water. The result adds `navigable`, and when it's false, `notNavigableReason` (`land`, `uncharted`, `shoal`, `hazard`, `no_depth` or `too_close`) and `nearestNavigable`: the nearest point that qualifies, with its `latitude`, `longitude`, `depthMeters` (the least round it), `depth` (as a depth sample gives it, the finest cell winning), `clearanceMeters`, and the `distanceMeters` and `bearingDegrees` from the point; or a `reason` when nothing in the radius qualifies. It searches the same grid `get_navigability_grid` builds. CAP has no coverage, so it returns `spec_not_supported_for_tool`; use `identify_features`. |
| `sample_cross_section` | No | Returns a depth cross section along a straight line between two positions, and the navigable width at a needed depth, at one time or over a period. See [Sample a cross section](#sample-a-cross-section). |
| `check_route` | No | Checks a route against the loaded data: land, drying ground, chart coverage, restricted and S-122 protected areas, and S-124 warnings; with a safety contour and depth, also depths and charted dangers; with a draft, the under-keel clearance; with an air draft, bridge spans against it; with wind or wave limits, the weather forecast along the route at the ETAs. Returns the verdict, each check's status, the findings, the clearance and the weather. See [Check a route](#check-a-route). |
| `plan_route` | Only with `routeName` | Suggests a route between stops (`from`, `to` and, for a whole itinerary in one call, `via`) for a `vessel` (the object `check_route` takes), and checks it. See [Plan a route](#plan-a-route). |
| `get_navigability_grid` | No | Returns water, land and charted depth over a box on a regular grid, with overlapping chart cells resolved as `check_route` resolves them. The reply is a summary: cell counts by class, the shoalest navigable cell, the largest connected navigable area, and, with `connect`, whether two positions join through navigable water. The grid itself goes to a file for code to read, by path on the server's machine or as an `s100://grids/{id}` resource from any client; `includeImage` adds a PNG. See [Navigability over an area](#navigability-over-an-area). |

### Session tools

Both hosts provide these tools. They change the host's in-memory state only.

| Tool | Changes state | What it does |
|---|---|---|
| `open_dataset` | Yes | Loads a dataset through the host's normal open path. `path` is a file (S-101 `.000`, HDF5 `.h5`, GML and others) or an exchange set (a folder with `CATALOG.XML`, or a `.zip` of one), detected automatically. `spec` optionally forces the product for a single file. Returns the new dataset ids, `spec`, bounding box, `count`, `loadDurationMs`, `timedOut` (for exchange sets) and `skipped` (why listed datasets were skipped), `deferred` and `note`. In SoundCharts, an S-57 exchange set of more than 50 cells opens without reading its cells: `deferred` counts the cells still to be read, `note` says they're read on demand, and `count` and `datasets` cover only cells already read, often none. A deferred cell is read when a tool needs it (see [Datasets that haven't been read](#datasets-that-havent-been-read)) or when the map shows its area at a scale that suits its usage band, and `list_datasets` lists it from then on. To have the map read cells, call `set_viewport`, then `await_settled` (`await_render_idle` can return before they're read). Otherwise `deferred` is 0 and `note` is `null`. When nothing loads or is deferred, the `dataset_load_failed` reason quotes the first five problems, such as an unreadable catalogue, unsupported products or orphan updates. For a single file no product recognises, it says why, for example an HDF5 file with no `productSpecification` attribute; pass `spec` to open such a file anyway. |
| `close_dataset` | Yes | Unloads a dataset by its `id` from `list_datasets` or `open_dataset`. In SoundCharts, a cell that `open_dataset` deferred has its cell name as its id, as the **Datasets** panel shows it. An unknown id returns `removed = false`, not an error. Returns `removed`, `count` and `removedDatasets` (`id`, `spec` and `deferred`, true for a cell that hadn't been read). |
| `close_all_datasets` | Yes | Unloads every dataset, including deferred cells that haven't been read. Useful for loops that load, render and unload without restarting. Returns `removed`, `count` (every dataset unloaded), `deferred` (how many of them hadn't been read) and `removedDatasets`, which lists only those that had. |
| `list_data_sources` | No | `s100 mcp serve` only. Lists the live data sources it can add: NDBC buoy observations (`ndbc.realtime`), own-ship weather from NMEA (`nmea.weather`), and AIS targets from Open Waters (`ais.openwaters`, no key needed) or aisstream.io (`ais.aisstream`). Each has its `id`, `name`, `description`, `group`, `maxViewportSpanDegrees` (the widest view it runs in; `null` for any), its `options` (`name`, `label`, `kind`, `required`, and for a key the `environmentVariable` that supplies it), `missing` (what it still needs, such as a key's environment variable) and the `datasets` already added, each with its `status` (`live`, `waiting`, `paused` or `failing`), `lastUpdated` and `lastError`. |
| `add_data_source` | Yes | `s100 mcp serve` only. Adds a live source to the catalog: `id`, and `options` as an object of values by name, such as `{"Input": "udp:10110"}` for `nmea.weather`. Its features then answer `identify_features` and the other query tools as they are when asked, and `render_to_image` draws them. It runs for the area set with `set_viewport`, and only while that's narrower than its range, so set the viewport first and allow a moment for its first data. A key is never an argument: set its environment variable (such as `ENCDOTNET_AIS_STREAM_KEY`) before starting the server. Returns the `datasetId` and its `status`. Remove it with `close_dataset`. `s100 mcp serve --source` adds one at startup, and `s100 sources` lists them. Served with the other tools that open datasets (over HTTP, only with `--allow-changes`). |
| `set_palette` | Yes | Sets the palette to `Day`, `Dusk` or `Night` (case-insensitive). Calling it with the current palette does nothing. Returns the applied and previous palette. |
| `set_display_category` | Yes | Sets the ECDIS display category to `DisplayBase`, `Standard`, `OtherInformation` or `All` (case-insensitive). Calling it with the current category does nothing. In SoundCharts it matches the `--display-category` startup option. `All` leaves out the S-101 shallow-water pattern, data-quality patterns and low-accuracy marker (viewing groups 90000, 90010 and 90011), which SoundCharts and `s100 mcp serve` hide by default. |
| `set_display_mode` | Yes | Sets a product's display mode (S-100 Part 9 §11.7). Only S-411 sea ice has more than one: `ice-concentration` (default), `ice-sod` (stage of development) or `ice-navigational`, a provisional preview derived from concentration that isn't a POLARIS or RIO product. Accepts the same values as `s100 render --display-mode`, and the product's own mode ids. `spec` selects the product (default `S-411`). Returns the applied and previous mode ids and whether the applied mode is `provisional`. Independent of `set_display_category`. |
| `set_catalogue_version` | Yes | Sets which bundled catalogue edition draws a product's charts: `catalogueVersion` is `latest` (the default; older charts are converted forward), `match` (each chart's own major.minor when it's bundled, otherwise the newest) or a bundled version such as `2.0.0` (drawn as-is; a newer chart isn't converted back). These are the values of `s100 --catalogue-version` and the SoundCharts **Edition** setting. `spec` selects the product (default `S-101`, the only one bundled at several editions). The product's open charts are reopened under the same ids; in the viewer the choice is saved as if made in **Catalogues**. Returns the applied and `previous` value, the `bundled` versions newest first, and `datasets`: each chart's `id`, the edition it's `drawnWith`, the edition it `declared`, the `reason` (`latest`, `matchedChart`, `matchFallback`, `noDeclaredEdition`, `pinned` or `pinUnavailable`), whether it was `converted` forward or is `olderThanChart`, `valuesNotInEdition` (for a converted chart, how many of its values the drawing edition doesn't have and leaves out), and a `description` such as `S-101 2.0.0 (made for 2.1.0)`. A version that isn't bundled is an `invalid_argument` error listing the bundled versions. `s100 mcp serve --catalogue-version` sets the starting value. |
| `set_chart_theme` | Yes | Switches the S-101 and S-57 visual portrayal theme: `chartTheme` is `ecdis` (default, standard S-101/ECDIS symbology) or `paper` (`paper-chart` / `paperchart` also accepted; IHO S-4 / INT 1 paper-chart overlay applied non-invasively over the active S-101 portrayal catalogue). Open S-101 and S-57 charts are reopened or redrawn under the same ids; in SoundCharts the choice is also saved and reflected in Settings and the Display popover. Calling it with the already-active theme redraws nothing. Returns `chartTheme`, `previous`, and `datasets` (the ids of open S-101 and S-57 charts). `s100 mcp serve --chart-theme` sets the starting value. |
| `set_time_step` | Yes | Moves the time of time-aware datasets (S-104, S-111, S-411, and the weather formats GRIB2, NetCDF and CAP) to a sample. The samples are every loaded dataset's steps together, as `list_time_steps` lists them for each. Pass `index` (zero-based, from `list_time_steps`) or `timestamp` (ISO 8601, snapped to the nearest sample). Returns the resolved index and timestamp. In SoundCharts it matches the `--time-step` startup option. |
| `set_viewport` | Yes | Sets the view. The two hosts take different arguments; see [set_viewport](#set_viewport). In SoundCharts with its map split, `map` names the map to move. |
| `render_to_image` | No | Returns a PNG of the current view as an MCP image. In SoundCharts it shows what the user sees; in `s100 mcp serve` it renders the session's datasets. See [Images](#images). S-104 is drawn with SoundCharts' own gauges and isolines, not IHO symbology ([S-104 portrayal](../src/EncDotNet.S100.Datasets.S104/README.md#portrayal)). In SoundCharts with its map split, `map` (an id from `list_maps`) names the map to render; without it, the active map. `s100 mcp serve` returns `map_not_found` for any `map`. |
| `export_chart_sheet` | Writes file when `outputPath` is set | SoundCharts only. Exports the active map view (or a named split `map`) with a traditional IHO S-4 / INT 1 nautical paper-chart surround: graduated Mercator lat/lon neatline border, dual-ring magenta compass rose, nautical-mile/metric scale bar, and framed title/metadata block. Supports `format: "png"` (default; returned inline as an MCP image block when `outputPath` is omitted, or written to `outputPath`) and vector `format: "pdf"` (requires `outputPath`). Accepts `width` (600–8192, default 1600), `height` (450–8192, default 1200), `dpi` (72–600, default 150), `title`, `magneticVariation` (degrees east positive), and `showCompassRose` / `showScaleBar` / `showTitleBlock` toggles. Uses the viewer's active chart theme (`ecdis` or `paper`) and palette (`day`, `dusk`, or `night`). Matches **File › Export Chart Sheet…** and `s100 render --sheet`. |

### Map and window tools

SoundCharts only.

| Tool | Changes state | What it does |
|---|---|---|
| `pick_features` | Only with `select: true` | Finds the vector features under a point on the live map. Pass a screen pixel (`x`/`y`) or a geographic point (`latitude`/`longitude`), not both. For a pixel measured on a `render_to_image` capture, also pass `imageWidth`/`imageHeight` set to the `width`/`height` that tool returned, so the pick uses the capture's exact framing. Without them, `x`/`y` are in the on-screen map's pixels. Like a click, it finds only what the map draws: S-412 and CAP warnings, surface analyses and tropical cyclones at the view time, and no S-124 part the map hides. The result has the same shape as `identify_features` (matches, `totalMatched`, `truncated`) plus `source` (`pixel` or `geo`) and the resolved `latitude`/`longitude`. Pixels outside the image or map, or before the map is laid out, are rejected. With `select: true`, the pick is also shown in SoundCharts, as a click does: the features fill the Object Information panel and the map highlights the point and the selected feature's outline. The result then has `selected: true`, and `dynamicFeatures` lists the overlay features at the point that Object Information shows too, such as own-ship (`sourceId`, `featureId`, `label`); a pick with only those is shown as well. Live feeds such as AIS targets and predicted tide stations are datasets, so they're among the matches. Coverage picks (S-102, S-104, S-111) have no outline and aren't shown. With the map split, `map` names the map to pick in (its pixels, its draw state); without it, the active map. The call doesn't make that map active, and with `select: true` Object Information reports the pick at that map and its time, not at the active one, with an Other maps row for each other map at another time. Every result has `shownIn`: for the top-ranked feature, each map in reading order with `map`, `shown` (whether it shows the feature at the pick now) and, when it doesn't, `reason`: `dataset_hidden` (the map doesn't draw its dataset: hidden there with `set_dataset_state` or a row's number chip, hidden by the display settings, or switched off), `not_at_time` (the map doesn't draw it at its own time: an S-124 part not in force then, or a dataset with no sample then) or `out_of_view` (the point is outside the map's view, or its pane is folded). Empty when nothing matched. |
| `capture_app_screenshot` | No | Captures the whole app window, including panels, timeline and status bar, as a PNG with a JSON block (`imageFormat`, `byteLength`, `width`, `height`, and `displayCombinationId` and `displayCombinationModified` for the view the map shows). Use it to see the UI, for example to confirm that `set_panel` opened a panel. `scale` (device pixels per logical pixel, `0.5` to `3`, default `1`) gives a sharper image, such as `2` for a high-DPI capture. `panel` crops to one panel: an id from `list_panels` (its dock, while it is showing) or `map` (the map with its overlays, such as the Time HUD). A smaller image costs an agent fewer tokens. Returns `window_not_ready` before the window is shown, `panel_not_found` for an unknown id and `panel_not_showing` for a panel that isn't on screen. |
| `list_panels` | No | Lists the activity panels in the left, right and bottom docks. Each reports `id`, `title`, `dock` (`Left`, `Right` or `Bottom`), `available` (some panels appear only in some states, such as `Vessels` while an AIS entry is loaded), `selected` (the active tab in its dock), `dockOpen`, and `showing` (`available`, `selected` and `dockOpen` together, and the dock on screen: a window under 900 px wide hides the bottom dock, and Check passage can fold the right dock to its edge). Use it to find panel ids for `set_panel` and to confirm a change. |
| `set_panel` | Yes | Shows or hides a panel. `panel` is an id from `list_panels` (case-insensitive), such as `Datasets`, `LayerStack`, `PickReport` or `Timeline`. `visible` defaults to `true`, which selects the panel's tab and opens its dock. `false` closes the dock if that panel is the one showing. A panel already in the requested state is left alone. Returns `showing`, `previousShowing` and `changed`. Errors: `panel_not_found` for an unknown id, and `panel_unavailable` for a panel that can't be shown now. |
| `get_live_status` | No | Says whether the situation shown is happening now. `live` is false when the clock was moved, paused or set to another speed, or when an AIS, position or sonar source in use is simulated or plays back a recording; each map then shows **Not happening now**. `reasons` gives the label's words, `clock` has `now`, `realTime`, `paused`, `rate` and `offsetSeconds`, and `sources` lists every source in use with its `role` (`ais`, `own_ship` or `sonar`), `name` (null for the own-ship simulator) and `kind` (`live`, `simulated` or `replayed`). Own ship that shadows an AIS vessel isn't listed: the AIS inputs answer for it. The Timeline's view time doesn't count; `get_timeline_state` has it. |
| `get_own_ship` | No | Reads own ship as the **Own ship** panel shows it: `visible`, `source` (`simulated`, or `ais` while it shadows an AIS vessel), `steerBy` (`heading` or `track`), `latitude`/`longitude`, the actual `cog`, `heading`, `sog` (m/s) and `sogKnots`, the `orderedCog`, `orderedSog` and `orderedSogKnots`, the engine `order` (`stop`, `dead_slow`, `slow`, `half`, `full`) and `trimKnots`, `held` and the `resumeOrder`, `turnRateDegPerMin` and its `turnPreset` (`gentle`, `standard`, `hard` or null), and `rateOfTurnDegPerMin`. While it follows a route, `route` has the `routeId`, `name`, `leg`, `nextWaypoint`, `xteMetres` (positive to starboard) and `xteLimitMetres`, `dtgMetres`, `dtgNm` and `ttgSeconds`. After **Start from** or **Shadow**, `vessel` has the `mmsi`, `name`, `mode` (`start_from` or `shadow`), `lastReportUtc`, `waiting`, `lost` and `lostForSeconds`. With a position input, `positionInput` includes its `kind`: `live`, `simulated` (made up) or `replayed` (recorded earlier). |
| `set_own_ship` | Yes | Positions and steers the simulated own ship, as the **Own ship** panel and the map do. Pass any of `latitude` and `longitude` (together; `lat`/`lon` also work), `cog` (course over ground, degrees true, `[0, 360)`), `sog` (speed over ground, m/s, at least 0) or `sogKnots` (knots), `order` (`stop`, `dead_slow`, `slow`, `half` or `full`), `heading` (degrees true, applied only with a position), `hold` (`true` holds the vessel, `false` resumes its last order, or, held in Track after a restart, sets off along the route from the nearest point ahead), `turn` (`gentle`, `standard` or `hard`), and `steerBy` (`heading` or `track`) with `routeId` and `join`. At least one is required. `sog`, `sogKnots` and `order` exclude each other. With a position, `cog` and `sog` apply at once; without one they are an ordered course that own ship turns toward at its turn rate and an ordered speed (the nearest engine order and a trim) that it gathers way toward. A speed or order ends a hold, and any course, speed, order or hold hands own ship back to steering by heading. `routeId` (or `steerBy: "track"` for the active route) follows a route by Track, makes it active and turns own ship on; it can't be combined with a position, course, speed, order or hold. When own ship is outside the route's cross-track limit, the panel asks how to join, so pass `join`: `nearest` (join at the nearest point ahead) or `first_waypoint` (start at WP 1); without it the tool returns `join_required` with `offTrackMetres`. `steerBy: "heading"` ends Track. Returns what was applied and own ship's state (as `get_own_ship`). Returns `own_ship_shadowing` while own ship shadows an AIS vessel (call `release_vessel` first), `route_not_found`, `route_has_no_leg` or `invalid_argument`. Works whether or not own ship is shown. Matches the `--own-ship-pos`, `--own-ship-cog` and `--own-ship-sog` startup options. |
| `show_own_ship` | Yes | Turns own ship on or off (`visible`), as the right rail's **Own ship** button does. Turned on off-screen, own ship is placed at the centre of the view, held, with a notification. `atCentre: true` places it there, held, without one. `centreMap: true` centres the map on own ship, as the context menu's **Centre** does. Returns own ship's state. Returns `map_not_ready` when `atCentre` has no map view, and `own_ship_shadowing` for `atCentre` while shadowing. |
| `helm_vessel` | Yes | Starts own ship from an AIS vessel (`mode: "start_from"`: it copies the vessel's position, course, speed and size once, then sails on its own) or shadows it (`mode: "shadow"`: it takes each of the vessel's reports until released), as the **Vessels** panel's **Start from** and **Shadow** do, and turns own ship on. `mmsi` is the vessel's MMSI. When the vessel isn't in the AIS picture yet, `waiting` is `true` and own ship jumps to it on its next report. Returns `waiting` and own ship's state (`ownShip`). |
| `release_vessel` | Yes | Lets go of the vessel own ship started from or shadows, as the panel's **Release** does. Own ship stays simulated where it is, at the size set in **Settings**, and the vessel shows again. Does nothing when no vessel is linked. Returns own ship's state. |
| `await_render_idle` | No | Waits until the live map settles, with no paint, refresh request or layer fetch for `quietPeriodMs` (default 250, `0` to `10000`), or until `timeoutMs` (default 5000, `50` to `120000`). Call it between `set_viewport` and `render_to_image` so the capture shows a settled view. It always waits at least the quiet period and watches the on-screen map, not the `render_to_image` copy. An animated move (`set_viewport` with `durationMs`, or the zoom buttons) counts as unsettled until it finishes, even when the window is covered and isn't painting. A layer that reports busy but stops painting doesn't hold the wait open. Returns `wentIdle`, `timedOut`, `waitedMs` and `paintsObserved`. With the map split it waits for every map; `map` waits for that map alone (only its paints, refreshes and busy layers count) and is echoed as `map`. |
| `get_render_stats` | No | Reports the cost of the latest on-screen map paint: `frameDurationMs`, `intervalMs` since the previous paint, `totalDrawCalls`, and a breakdown by `style` (`calls`, `durationMs`, slowest first). A rolling `window` covers up to 4,096 recent paints, so an expensive frame isn't lost once the view settles: `count`, `firstSequence`/`lastSequence`, the maximum, mean, median and 95th percentile of frame time (`frameMaxMs`, `frameMeanMs`, `frameP50Ms`, `frameP95Ms`) and vector style time (`vectorMaxMs`, `vectorMeanMs`, `vectorP95Ms`), and `maxTotalDrawCalls`. `window.slowestFrame` gives the slowest paint's sequence, time, duration, instrumented and uninstrumented time and draw calls. Pass `resetWindow: true` to clear the window after reading, for example before and after an interaction. Returns `hasData = false` before the first paint. `totalDrawCalls` counts map style draws (basemap, overlays, untiled layers) but not chart content from the tile cache, so a count of 1 or 2 doesn't mean the chart is empty; check with `render_to_image`. With the map split it reports every map's paints together; `map` reports that map alone and is echoed as `map`. |
| `await_settled` | No | Waits until the view is settled: every chart cell the load-as-you-pan coordinator ranks as visible for the current view is loaded (cells ahead of the view, covered by finer cells or without a footprint don't count), and every visible tile slot of every visible tiled layer shows its own target tile, not a fallback band, a replaced layer's tile, a tile held for a sibling layer or another scale class, with no visible tile work left. The state must hold for `confirmMs` (default 250, `0` to `10000`). Returns `settled`, `timedOut`, `settleMs` (from the last `set_viewport` to the frame that completed the view, not counting `confirmMs`), `waitedMs`, `hadTrigger`, and the last reading: `loads` (`evaluationPending`, `queuedVisible`, `runningVisible`, `queuedOther`, `runningOther`, `loaded`, `deferred`) and `tiles` (`layersConsidered`, `layersNotPainted`, `layersIncomplete`, `missingTiles`, `pendingVisibleTiles`). `timeoutMs` defaults to 60000 (`50` to `600000`). The tile renderer starts recording what each layer shows at the first `set_viewport` or `await_settled`. Used by PerfRunner's settle runs. With the map split it waits for the active map; `map` waits for that map's tiles instead (the chart cells every map needs must still be loaded). |
| `get_process_metrics` | No | Reports process CPU, GC and memory for performance runs. `window` is `read` (default), `start` (open a window and sample peaks every 100 ms), `restart` (report and open the next window at the same reading) or `stop`. `window` in the reply gives `wallMs`, `cpuMs`, `coresBusy` (CPU ÷ wall), `cpuUtilisation` (÷ processor count), `gcPauseMs`, `gcPauseShare`, collections by generation, `allocatedBytes`, `allocationRateBytesPerSecond`, and sampled peaks of working set, GC heap, GC committed and tile-cache native bytes. `memory` gives the current `gcHeapBytes`, `gcCommittedBytes`, `workingSetBytes`, `privateBytes`, `tileNativeBytes`, `tileCount`, and `tileGpuBytes` and `tileGpuTextures` (GPU tile textures, each counted once however many maps draw it); `frames` the paint `p50Ms`, `p95Ms` and `maxMs` over `get_render_stats`' window; `environment` the `luaEngine`, GC mode, processor count, OS, runtime, `renderCacheDirectory` and whether the build is `optimized`; `scheduler` (while a window is open) the work scheduler's `workers`, `busyMs` and `coresBusy`, job waits by class (`visibleWait`, `predictedWait`, `backgroundWait`: `count`, `p50Ms`, `p95Ms`, `maxMs`), how long jobs held a worker (`visibleRun`, `run`), jobs `completed` and `cancelled`, `queuedNow` by class and the GC pause governor's `allocationHeavyLimit`. |
| `portrayal_prewarm` | With `enabled` | Reads the background portrayal pre-warm, which portrays load-as-you-pan cells into the portrayal cache while the map is idle: `state` (`off`, `idle`, `working`, `paused`, `cache_full` or `complete`), `warm` and `total` cells, whether it's `enabled`, and `concurrencyLimit`, how many cells it may portray at once. That limit is the work scheduler's admission of allocation-heavy background jobs, which every such job shares: it grows while GC pauses take little of the wall time and halves when they climb, up to the processor count less two; `S100_PREWARM_CONCURRENCY=<n>` fixes it at `n`. `enabled: "on"` or `"off"` overrides the setting for this session without saving it; `"setting"` drops the override. |
| `get_depth_basis` | No | Reports what the depths and safety contour drawn on the chart are relative to, as the status bar's **DEPTHS** indicator shows it. `kind` is `charted` (charted depths, relative to each dataset's vertical datum), `adjusted` (charted depth plus S-104 water level, when **Water level adjustment** is on; `waterLevelStepTime` is then the time the drawn layers are for, `coversWholeView` is false when part of the view isn't adjusted, and `datum` is `unknown` when water level is applied over an undeclared datum) or `none` (no active S-101, S-57 or S-102 dataset, so the indicator is hidden). `reason` is `not_applied` when an active S-104 dataset meets the view but isn't applied to the chart. It is `product_not_adjusted` when adjustment is on and water level is available, but every depth source in view is drawn as charted (translated S-57 cells): `display` then reads "Charted · S-57 not adjusted". `waterLevelStatus` uses the `check_route` codes (`no_coverage`, `before_start`, `after_end`, `no_data`, `datum_mismatch`). It also returns `viewTime`, `coversWholeView`, `datum` (`same`, `different` or `unknown` between the depth and water-level sources in view), `display` (the indicator's text as the user reads it, such as "Charted · water level not applied"), and the `depthSources` and `waterLevelSources` in view, each with its `id`, `spec`, `verticalDatum` code and `verticalDatumLabel`, and for S-104 its `kind` (`grid` or `station`), `start`, `end` and `run`. With tide predictions in use and stations in reach of the view, `waterLevelSources` also has one row with `spec` and `kind` `prediction`; `predicted` is `none`, `part` (S-104 covers the rest) or `all`, and `display` says so ("+ water level 14:20 · predicted"); `predictedStations` names the stations in reach; `offersPredictions` is true when the flyout offers **Use tide predictions** (they're off, no S-104 meets the view and a station is in reach); and `predictionsStale` is true when there's newer data than the station list. `updating` is true while the map is still re-drawing its depths for a newer water level: `waterLevelStepTime` is then the time drawn so far, and `display` ends with "· updating". Wait until it's false before reading the adjusted time after moving a map's time. The indicator follows the active map's view; with the map split, `map` (an id from `list_maps`) reads another map's view, at that map's own time and with the water level adjustment it draws, without making it active. |
| `get_legend` | No | Reads the legends of what the map draws: one section per product or overlay (several datasets of a product, such as seven S-102 tiles, make one section; each weather grid field, such as wave height, is its own), in draw order, top first. Each section gives its `id` (the spec, or a weather field's sub-layer key such as `weather.wave.height`), `spec`, `title`, `source` (the dataset's name or "7 datasets"), `datasets`, `inView` (whether one of its datasets meets the map view; the service updates it on pan end, and `get_legend` takes the current view), `expanded`, `timeState` (`none`, `data`, or `no_data` when none of its datasets has data at the view time) with `time`, the Datasets row's time text, `caption`, `marinerSettings`, and `groups` of `rows` per sub-layer (each with `kind`: `swatch`, `area`, `symbol`, `line` or `fill` (an area fill pattern), `label` and, for a swatch or area, `color` in the current palette). Only sections in view unless `all: true`; `notInViewCount` counts the rest. While Check route is on, the route check's section (`id` `RouteCheck`) is on top, always in view: "UKC at ETA" (when the checked route's clearance check ran), "Findings" (the marker shapes for Must review, Check and Info, a sleeve for a stretch of the route, and the cross-track corridor's dotted edge) and "Weather" (the storm at ETA); without a draft its `caption` says the line isn't coloured by clearance. Also returns `tabShown` (whether the Legend tab is showing) and the `palette`. The Legend follows the active map: the datasets it draws and its view. With the map split, `map` (an id from `list_maps`) reads another map's legend and position row, from the datasets that map draws and its view, without making it active. |
| `set_legend` | Yes | Changes the Legend tab; every argument is optional and omitted ones are left as they are. `open: true` shows the tab (opening the right dock), `open: false` closes it (the dock goes back to the tab it showed before, or closes). `inView` sets the tab's scope (`true` In view, `false` All loaded). `section` with `expanded` expands or collapses that section (remembered per section); with `open: true` the tab also scrolls to the section, switching to All loaded or clearing the filter if they hide it. While the tab is shown, the Check route map card at the map's bottom left hides and the map's legend reserve drops to 0. `section` with `findRow` (a row label from `get_legend`) rings that row's features drawn in the map view, as hovering the row does (up to 100), or for a band of a colour or arrow ramp tints the band's area in view; the rings and tint clear when the map moves, and `findRow: ""` clears them. Returns the `scope` (`in_view` or `all_loaded`), as `legend` what `get_legend` returns for that scope, and as `find` what is ringed now (`section`, `row`, `kind` — `features`, `band` for a colour or arrow ramp band, or `none` — `matched` (for a band, the coverage layers that tint), `ringed`, the `rings` with their geometry kind and centre, and for a band `tint`: `viewPercent`, `areaSquareKilometres`, the tinted bounds and the mask size), or null. Replaces `get_map_legend` and `set_map_legend`; the card's fold to its "Legend" chip is kept per user but has no tool. |
| `search_chart_reference` | No | Searches the chart reference: the feature types, symbols, line styles, area fills, attributes and display settings of a product's feature and portrayal catalogues, as SoundCharts has them loaded (a catalogue you add or replace is searched as it draws), with what each feature type's portrayal rule draws. `query` matches without regard to case. Hits are ranked: an exact code or S-57 acronym (`match` `exact_code`, so `BCNLAT` finds Lateral Beacon first), then a name or code prefix (`name_prefix`), then other text (`text`): names, definitions, symbol descriptions and the value labels rules test, so `red` finds Lateral Beacon. `spec` limits the search to one product (for example `S-101`); without it every product is searched. `kind` limits it to `feature_type`, `symbol`, `line_style`, `area_fill`, `attribute` or `display_setting`. `limit` (1 to 500, default 50) caps the hits and sets `truncated`. Each hit gives its `key` (`<spec>/<kind>/<code>`, such as `S-101/FeatureType/LateralBeacon`), `spec`, `kind`, `code`, `name`, `alias` (the S-57 acronym), `match` and a one-line `summary` ("Draws BCNLAT21, BCNLAT15 and 4 more · Display base", "Used by LateralBeacon", "Used inside AIRARE02" for a symbol only a line style or area fill places, "Not used by a rule", or "Family of" and the number of symbols for a family). Also returns the products `searched` and every `product` the chart reference describes, with `loaded` true for those with datasets open: loaded products first, then every other catalogue, S-401 included. The first search of a product builds its index, a few hundred milliseconds; later ones reuse it until the product's feature or portrayal catalogue changes. Returns `chart_reference_product_not_found` for a `spec` without a portrayal catalogue. |
| `get_chart_reference_entry` | No | Reads one chart reference entry by the `key` `search_chart_reference` returns; the code matches without regard to case, and the kind can be written `FeatureType` or `feature_type`. It returns the `key`, `spec`, `kind`, `code`, `name`, `alias`, `definition` and `summary`, and one of: `featureType` (`isAbstract`, `primitives`, `ruleFile`, `portrayed`, `displayCategory` and `chart1Section` from its most visible viewing group, `attributes`, `draws` and `viewingGroups`); `item` for a symbol, line style, area fill or family (`fileName`, `source` (the symbol's `iho:source`), `isFamily`, `members`, `family`, `usedBy`, `namedByRules`, `usedIn` (the keys of the line styles and area fills that place a symbol), `places` (the symbols a line style or fill places), `unreached` (no rule names it, and no line style or fill a rule names places it)); `attribute` (`valueType`, `listedValues` with `code`, `label` and `definition`, `conditionedFeatureTypes`); or `displaySetting` (`type`, `default`, `conditionedFeatureTypes`). Each of `draws` and `viewingGroups` says `what` (`symbol`, `line_style`, `area_fill`, `family`, `color_fill`, `pen` or `viewing_group`), the `item`, its `key` when it has an entry, a `detail` (a pen's dash and width, a viewing group's name and category), the `conditions` that choose it, the `ruleFile` and `line`, and the shared rule it comes through (`viaRule`, `rulePath`). A condition is data: `kind` (`attribute`, `context_parameter`, `feature_type`, `primitive`, `expression` for text the reader can't break down, or `otherwise`), `operator`, `subject`, `index`, `value`, the rule's `text` and its `line`; `colour[1] == 3` is `attribute` `colour`, index 1, `equal`, `3`. `links` name the related entries once each, with a `relation` (`draws`, `used_by`, `used_in` (a line style or fill that places the symbol), `places` (a symbol the line style or fill places), `member`, `family`, `attribute`, `setting` or `conditioned_feature_type`), `key` and `name`. Returns `chart_reference_entry_not_found` for a key that names no entry. |
| `open_chart_reference` | Yes | Opens a chart reference entry in the Reference tab of the right dock and switches the dock to that tab, as selecting a row in Chart reference does; Object information keeps its pick. `key` is a key from `search_chart_reference` (`S-101/FeatureType/LateralBeacon`) or the link `soundcharts://reference/S-101/Symbol/BCNLAT21`; the code matches without regard to case. Opening adds the entry to the tab's back/forward history, unless it is already shown. Omit `key` to report the entry shown without changing it. Returns the entry shown: its `key`, `name`, `kind` and `link` (all null before any entry is opened), `canGoBack`, `canGoForward`, and the `trail` (the breadcrumb's keys, the shown one last). Returns `chart_reference_entry_not_found` for a key that names no entry and `chart_reference_product_not_found` for a product without a portrayal catalogue. |
| `list_catalogues` | No | Lists the feature and portrayal catalogues SoundCharts draws each product with: every product it knows (bundled, custom, and from `--feature-catalogue` / `--portrayal-catalogue`), by spec number. Each product gives its `spec`, `name` (the feature catalogue's declared name), `builtInProduct` (false for a product SoundCharts doesn't include), `changed` (anything not built in), `problem` (a catalogue in error or missing), `loadedDatasets` (the loaded datasets its catalogues draw; S-57 cells count for S-101), and a `feature` and `portrayal` catalogue. Each catalogue gives its `status` (`in_use`; `error` when the configured catalogue failed to load and `drawing` is the one used instead, usually the built-in; `missing` when there's none, so datasets of the product won't open; `not_required` for a product SoundCharts draws itself, such as S-104), the `source` configured (precedence: command line > custom > built-in), the one `drawing`, what it `overrides`, the `error`, and `keptAfterRestart`. A source gives its `origin` (`built_in`, `custom` or `command_line`), `path`, `name`, `version` and `versionDate`. `spec` limits the list to one product; an unknown one returns `catalogue_product_not_found`. |

### Sonar tools

These are in the `map` toolset. They read SoundCharts'
[forward-looking sonar](live-sonar.md), so they give what the **Sonar** panel
and **Object information** show. None of them turns the sonar on or changes its
settings. All three say when the depths come from the simulator, which makes
them up from the loaded charts.

| Tool | Changes state | Purpose |
|---|---|---|
| `get_sonar_status` | No | Reads the sonar. Takes no parameters. Returns the `time` read; `status` (`running`, or why not: `off`, `no_input`, `own_ship_off`, `no_position`, `waiting_for_pings`, `not_placed`, `input_failed`, `finished`, `no_charts` or `failed`) and `active`; `source` (`live`, `simulator` or `recording`); every one of the `inputs`, with its `id`, `name`, `kind`, `state`, `error` and `lastPingAt`; `lastPingAt`; the swath's `bounds`, `cellSize` in `horizontalCrs` units and `cellSizeOnGroundMeters`; and what depths are measured from: `verticalReference` (`waterline`, `vertical_datum` or `waterline_unreduced`), `verticalDatum` and, when depths are reduced to a datum, the `waterLevel` used. |
| `sample_sonar_depth` | No | Reads the observed depth at `latitude` and `longitude` beside the charted one. See [Compare the sonar with the chart](#compare-the-sonar-with-the-chart). Returns `sonar_off`, `no_sonar_depth` where the sonar has seen nothing, or `invalid_argument`. |
| `list_sonar_findings` | No | Lists what the sonar found in the water ahead of own ship, as **WATER AHEAD** does. Takes no parameters. Returns `status`, `source`, `checked` and `checkedAt`, `draughtMeters` and `requiredUkcMeters`, the `corridor` (`origin`, `directionDegrees`, `lengthMeters`, and the fractions of it with a confirmed depth, a clearance and a comparison), `minimumClearanceMeters` and `findings`. |

#### Compare the sonar with the chart

`sample_sonar_depth` returns:

| Field | Meaning |
|---|---|
| `observedDepthMeters` | The confirmed depth, or the last one seen while `confirmed` is false. Measured from `verticalReference`. |
| `uncertaintyMeters`, `confidence`, `confirmed`, `soundings` | How far to trust it. A depth is confirmed once enough recent pings agree on it. |
| `observedAt`, `ageSeconds` | When the place was last observed. |
| `source` | `live`, `simulator` (made up from the loaded charts: not an observation) or `recording` (measured earlier). |
| `charted`, `waterLevel` | The charted depth and the water level, in the form `sample` returns them. |
| `adjustedChartedDepthMeters`, `waterLevelTime` | The charted depth plus the water level at that time, which for a recording is when it was recorded. `sample` with `quantity: "depth"` and `time` set to `waterLevelTime` returns the same value as `availableDepthMeters`. |
| `differenceMeters` | The observed depth less the charted one on the same reference. Negative where the sonar reads shallower. |
| `comparison` | `compared`, or why there's no difference: `not_confirmed`, `no_charted_depth`, `charted_sounding`, `datum_mismatch` or `no_water_level`. |
| `datum` | `same`, `different`, or `unknown` when a dataset doesn't declare its datum, which makes the difference uncertain. |

The charted depth stays the official one.

#### Read the findings

Each finding is a `ukc_breach` (less than the required under-keel clearance) or
a `chart_discrepancy` (more than 1 m shallower than the chart). It has the
worst point's `position`, its `bearingDegrees`, `rangeMeters` and
`distanceAlongMeters` from the bow, `timeToReachSeconds`, `clearanceMeters`,
and the same depth fields as `sample_sonar_depth`. Too little water comes first,
then each kind is worst first, with at most 10 of each.

> [!IMPORTANT]
> An empty list doesn't mean the water ahead is clear. `checked` is false when
> no depth ahead is confirmed, and `corridor.confirmedFraction` says how much of
> it is.

### Split map tools

SoundCharts only. SoundCharts can split its map into side-by-side panes, each
with its own view, its own subset of the loaded datasets and its own time.
Each pane is a map with an opaque, stable id such as `map-2`.

The map tools take an optional `map`, an id from `list_maps`: `set_viewport`,
`fling`, `pick_features`, `render_to_image`, `identify_features`, `sample`,
`await_settled`, `await_render_idle`, `get_render_stats`, `get_legend` and
`get_depth_basis`. Without it they act on the active map (`await_render_idle`
and `get_render_stats` cover every map). They never change which map is active; `set_active_map` does. An unknown
id returns `map_not_found` with the known ids. While the panes are linked
(`set_map_link`), moving one with `set_viewport` or `fling` moves the others.
Both report `map`, the id of the map they moved (the active map when `map` was
omitted), and `linkedMaps`, the ids of the other maps that moved with it
through the link (empty when the panes aren't linked).

Each map draws its own subset of the Datasets list. `set_dataset_state` with
`map` shows or hides a dataset in that map only; without `map`, `visible`
applies to every map. A new pane starts with the active map's datasets shown
and hidden. `list_maps` reports each map's `datasets`, as its header's "2 of 4 datasets"
counts them, and `list_datasets` and `set_dataset_state` report `shownIn`, the
ids of the maps a dataset is visible in, as its number chips show. These count
visibility only: the display settings can still hide a dataset in every map.
The `get_timeline_state` lanes' `shownIn` lists the maps that draw the lane,
which also leaves out datasets the display settings hide.

Each map also has its own time. `set_view_time` and `step_time` take `map`;
without it they move the active map, as the Time HUD does. While the times
are linked (the default; `set_time_link`), moving one map's time moves the
others by the same amount, so each keeps its offset from the active map.
`set_view_time`'s `tide` jumps move the named map alone and re-capture its
offset, as its time chip does. `list_maps` and `get_timeline_state` report
each map's `time`, whether it's `live` and its `liveOffset`, and the
link. Offsets are ISO 8601 durations, such as `PT6H12M` or `-PT45M`.
`identify_features`, `pick_features`, `sample` and `sample_cross_section`
without a time use the named map's time, `get_depth_basis` with `map` reads
the water level adjustment that map draws at its time, and `pick_features`'
`shownIn` reports
`not_at_time` for a map that doesn't draw the feature at its time. Pane times
aren't saved: a restored split opens every pane at the start-up time, linked,
with no offsets. `s100 mcp serve` has one map and returns `map_not_found` for
any `map`.

| Tool | Changes state | What it does |
|---|---|---|
| `list_maps` | No | Lists the maps in reading order (left to right): each map's `id`, `label` (`Map 1`, `Map 2`; it changes when the panes swap, the id doesn't), `name` (from `set_map_name`, or `null`), `active`, `linked`, `folded` (its pane folded to a strip because the window is too narrow, or by the user) and `viewport` (`south`, `west`, `north`, `east`, `centerLatitude`, `centerLongitude` and `scaleDenominator`; `null` before the map is laid out) and `datasets`: `shown` and `total` (how many of the Datasets list are visible in it, as its header's count says) and `hidden`, the ids hidden in it, in Datasets-list order. It also gives each map's `time` (UTC, or `null` while no time-aware data is loaded), whether it's `live`, its `liveOffset` while Live (`PT6H` for the header's "Live +6 h", `PT0S` in real time; `null` while pinned) and `timeLinked` (whether the times are linked). Also returns `split`, `linked` and the `active` id. |
| `set_split_map` | Yes | `open: true` splits the map, as the title bar's **Split map** button does: a new pane opens at the active map's view and time, with its datasets shown and hidden, and becomes active. `open: false` closes every pane but the active one, which keeps its view and datasets, and turns the link off. Opening a split map, or closing one that isn't, changes nothing. A session started with `--mcp` doesn't save the split. Returns what `list_maps` returns. |
| `set_active_map` | Yes | Makes `map` the active map, as a click in its pane does: the status bar, Legend, keyboard and the map tools called without `map` follow it. Activating a folded pane unfolds it. Returns what `list_maps` returns; `map_not_found` for an unknown id. |
| `set_map_link` | Yes | `linked: true` links the panes' views, as a pane header's chain does: the other panes move to the active map's centre and keep their scales, so the scale ratio between them holds from then on, and moving any pane moves the others. Rotation isn't linked. `linked: false` unlinks. Closing the split unlinks, and the link isn't saved. Linking a single map returns `invalid_argument`. Returns what `list_maps` returns. |
| `set_map_name` | Yes | Names a pane: its header shows `name` (up to 40 characters, such as `S-57` or `Low water`), while chips and the status bar keep the short label (`Map 2`). A blank or omitted `name` goes back to the label. The name is saved with the split. Returns what `list_maps` returns; `map_not_found` for an unknown id. |

### Timeline tools

SoundCharts only.

| Tool | Changes state | What it does |
|---|---|---|
| `get_timeline_state` | No | Reads the Timeline as the user sees it: `mode` (`live` while the view time follows now, else `pinned`), `now`, `viewTime`, the loaded range (`minimum`, `maximum`, `sampleCount`), `coverage` windows (gaps lie between them), forecast `runs`, `nowInCoverage`, `forecastEnded`, the displayed `readout`, `offset` and `summary`, the status `message` and `messageAction`, the axis `window`, its `preset`, the `step` and its `stepDriver`, and the collapsed `gaps` with their `length`. For each time-aware layer (`layers`) it gives its `drawnTime` (null when it has no data near the view time and hides), `previousSample` and `nextSample`, its `time` as the Datasets list shows it (`08:00Z · T+20 h`, `no data · last 18:00Z, 6 h earlier`, `No analysis at view time`, `drawing…`), whether it's `hidden` or `drawing`, and, for a layer drawing stale data such as a surface analysis over 6 hours old, `staleHours`, its age to the nearest hour, and its row's warning `tag`: `Hidden` for a hidden layer, or `Beyond forecast` or `Before track` for a tropical cyclone outside its track and forecast, whose cone still draws so it isn't `hidden`. `inMapView` says whether **In map view** is on, `layout` is `lanes` or `strip`, and `showOnline` says whether lanes also show Library data that isn't loaded. `lanes` lists each lane: `id`, `label`, product `group`, whether it's `listed` or folded away, whether its footprint is `inMapView`, `expired`, its `time`, whether it's a `library` lane, `newRun`, and its Library `windows` (item id, `online`/`on_disk`/`loaded`, start, end, run), whose ids work with `library_action`, its `sub` line (`adv 20 · 6 h` for a tropical cyclone), and for a tropical cyclone the `issued` and `nextIssue` times of its diamonds and its `stepTicks`, one per forecast point. While the map is split, `shownIn` lists the ids of the maps that draw the lane, in reading order (its number chips), and `dimmed` is true for a lane the active map doesn't draw: it stays in place, faded. While the map draws a new time, `message` reads `Drawing … · N of M layers ready`. While Check route is on and the passage has ETAs, `passage` describes the passage lanes above the product groups: the `departure`, `arrival`, `minUkcTime` and `verdict`, whether it's `stale`, the bar's `start` and `end` and the `minUkcPosition` tick on the axis (0 to 1), `canFollow`, and the departure-window lane's `departurePosition`, `windows` label and `windowSegments` (each with its `kind` and axis `start`/`end`). `followPassage` says whether **Follow passage** is on. While the **Tide predictions** lane shows, `tidePredictions` gives the `stationId` it follows (the station nearest the map centre), its `station` text as displayed, and its `extremes`: each high or low's `kind`, UTC `time`, `heightMeters` above the station's datum, `label` and axis `position` (0 to 1). With only that lane, `summary` reads "Tide predictions only: no time-varying datasets loaded." The state is the active map's; `timeLinked` says whether the maps' times are linked, and `maps` lists each map in reading order with its `map` id, `active`, `time`, `live`, `liveOffset` (while Live) and `offset` from the active map, as ISO 8601 durations (`PT0S` for the active map). Layer times settle after the map refreshes, so call `await_render_idle` after `set_view_time` before reading them. |
| `set_view_time` | Yes | Moves the Timeline as scrubbing or **Now** does. Give one of `time`, `live` or `tide`. `time` is `now` (the view then follows now), an ISO 8601 time, or an offset from the map's time (`+6h`, `-30m`, `+1d`). `live: true` goes Live, as `now` does. `tide` is `next_low_water` or `next_high_water`: the map jumps alone to the next low or high water at the tide station in its view, as its time chip does, which needs tide predictions on and a station within 10 km of the view's centre. `snap` is `exact` (default; layers apply their own time limits, so you can test times between samples) or `nearest` (the nearest loaded sample). Choosing a time leaves Live mode. With the map split, `map` (an id from `list_maps`) names the map to move; without it, the active map. While the times are linked the other maps move by the same amount, or go Live at their offsets; a `tide` jump moves only the named map and re-captures its offset. Returns the `get_timeline_state` payload, `view_time_not_applied` when no time-aware dataset is loaded or no station is in reach, or `map_not_found`. `now` works past every loaded window: Live follows the clock and layers without data hide. |
| `step_time` | Yes | Steps the Timeline as its step buttons and arrow keys do. `direction` is `next` or `previous`. `unit` is `10min`, `1h`, `6h` or `1d` (landing on whole units), `sample` (of the step-driver layer), `boundary` (dataset and run starts and ends), `data` (the next or previous cluster, skipping gaps) or `current` (the Timeline's chosen step). `count` repeats it. Pins the time. With the map split, `map` names the map to step; without it, the active map. While the times are linked the others move by the same amount, so the offsets stay fixed. Returns `view_time_not_applied` when there's nothing further that way, or `map_not_found`. |
| `set_time_link` | Yes | `linked: true` links the panes' times, as the Timeline's **Link times** button does: each pane keeps its offset from the active map from then on, and the panes take the active map's mode (Live or pinned). `linked: false` unlinks them and leaves each where it is. `offsets` sets offsets from the active map directly, as ISO 8601 durations by map id (`{ "map-2": "PT6H12M" }`): each named map moves to the active map's time plus its offset, Live at that offset while the active map is Live. The link starts on and isn't saved. Returns the `get_timeline_state` payload; `invalid_argument` for a malformed duration or a non-zero offset for the active map, `map_not_found` for an unknown map. |
| `set_timeline_view` | Yes | Changes what the Timeline shows, as its preset menu, wheel, drag, **In map view** and **Collapse to strip** do. Pass at most one of a `preset` (`now_6h`, `today`, `next_48h`, `this_run`, `in_view` for the data of the layers in the map view, or `all_loaded`), `zoom` (`in` or `out` around the view time), or a custom `start` and `end`. You can also pass `inMapView` (list only the layers whose footprint intersects the map view, which then set the axis; the rest fold into one row), `showOnline` (show Library data that isn't loaded: online dashed, on disk outlined) and `layout` (`lanes` or `strip`), which apply first. Leaves the view time alone. |

### Dataset and notification tools

SoundCharts only.

| Tool | Changes state | What it does |
|---|---|---|
| `set_dataset_state` | Yes | Shows or hides a loaded dataset (`visible`), sets its `opacity` (0 to 1) and moves it in the draw order (`order`: `up`, `down`, `front` or `back`), as the Datasets list's eye icon, opacity control and move buttons do. With none of them, it only reports the state. Use it to show datasets that load hidden, such as gridded S-104 surfaces or duplicate exchange-set variants. With the map split, `map` (an id from `list_maps`) shows or hides the dataset in that map only, as a row's number chip does; without it, `visible` applies to every map. `opacity` and `order` are the same in every map, so pairing either with `map` returns `invalid_argument`. Returns the state before and after (`visible` and `previousVisible` are for the named map, else for any map; `position` and `previousPosition` are rows in the draw order, 0 on top), `changed`, `viewingGroups`: the dataset's own viewing-group filter (`shownOnly`, `hidden`), or null, and `shownIn`: the ids of the maps it's visible in afterwards, in reading order. Check route sets `shownOnly: [52270]` on a received S-421 route's dataset so only its action points draw. Returns `dataset_not_found` for an unknown id and `map_not_found` for an unknown map. |
| `select_dataset` | Yes | Selects a loaded dataset in the Datasets panel, as clicking its row does, so the inspector and the map's validation overlay follow it. `tab` (`dataset` or `layers`) switches the inspector tab; otherwise the tab is kept. The findings themselves are in the bottom dock's Validation tab: `set_panel Validation` opens it, `get_validation_groups` lists them, and the `ui_*` tools read its rows. It doesn't open the panel; call `set_panel Datasets` first to see it. Returns `id`, `spec`, `previousId`, the `tab` shown, `deferred`, and a `validation` summary: `state` (`ready`, `no_rule_pack`, `not_loaded`, `checking` while the check runs, or `failed` when the check itself failed), `total`, `criticals`, `errors`, `warnings`, `infos`, `expected` (findings a standard says to expect, such as S-58 Check 2000 errors that S-65 Annex C says to ignore; they're not counted by severity), `located` (findings with a location, which the overlay draws) and `message` (the inspector's Validation line: the counts in words, such as "101 critical, 3 warnings", or the check's state), and `workarounds`: the portrayal workarounds that concern the catalogue drawing the dataset (named adaptations of known defects in an upstream catalogue), each with `id` (such as `s128.outline-only`), `status` (`applied`, `defect_absent` or `check_failed`), `hook`, `reason`, `upstreamIssue` and `detail`. Validation runs when a dataset loads, and `open_dataset` returns after it. For a dataset still loading or being checked, the tool waits up to `timeoutMs` (default 10000). An exchange-set cell that isn't loaded until it's in view reports `not_loaded`. Call `await_render_idle` before `capture_app_screenshot` so the overlay has painted. Returns `dataset_not_found` for an unknown id. |
| `get_validation_groups` | No | Lists a loaded dataset's validation findings grouped as the bottom dock's Validation tab groups them: one group per rule, severity, expected-by clause, object class and attribute, Critical first, then Error, Warning, Info and expected, larger groups first. Each group gives `ruleId`, `severity`, `expectedBy`, `featureType`, `attribute`, `title` (the rule's description, or "For example:" and a message), `description`, `check` (the published check and clause), `count`, `shown` and `located`. `datasetId` defaults to the selected dataset. `search` takes the tab's syntax (words, `rule:`, `class:`, `attribute:`, and `-` to hide) and `severities` any of `critical`, `error`, `warning`, `info`, `expected`; they filter the result only, not the tab. `includeFindings` lists each group's findings (`message`, `featureId`, `latitude`, `longitude`), up to `maxFindingsPerGroup` (default 20, at most 500). Returns `dataset_not_found` for an unknown id and `invalid_argument` when no dataset is selected and none is given. |
| `list_display_combinations` | No | Lists the display combinations, as the map's **View** menu does: the built-ins (`charted`, `charted-bathymetry`, `pilotage`, `passage-planning`, `all-loaded`) and the user's own views. Each has `id`, `label`, `origin` (`built_in` or `user`), `products` (`S-101` covers S-57 and S-401 cells, `Weather` covers GRIB2 and NetCDF; empty means every product), `loadedProducts`, `notLoadedProducts`, `category`, `description` and `ladderStep`. Also returns the `loadedProducts`, the `activeId` (null for **Custom**), whether it's `modified`, and the `changes` the Display controls show (`Changed: Display category Standard → All.`). |
| `set_display_combination` | Yes | Applies a display combination by `id`, or the active one again with `reapply: true`, as the **View** menu and **Reapply** do. Datasets of products it leaves out are made inactive, which takes them out of the S-98 rules and pick, not only the drawing; datasets of products it includes are made active. It also sets the combination's display category, viewing groups, layers and sub-layers. It never changes mariner safety settings, the **Navigational warnings** switch, display planes, the palette, own ship, AIS or routes, and route checks still use every loaded dataset. Products it names that aren't loaded aren't fetched. Returns `previousId`, `activeId`, the `datasets` whose Active flag changed and the `notLoadedProducts`. There's no tool to save, rename or delete views. Returns `display_combination_not_found` or `no_active_display_combination`. |
| `get_weather_display` | No | Returns the **Weather** section of **Display controls**: `isobars`, `windSpeedFill`, `waveArrows`, `isotherms`, `currents`, `airTemperature`, `precipitation`, `precipitationAmount`, `thunderstormRisk` and `cloudCover` for weather grids, and `windRadii`, `pastTrack` and `forecastTimes` for tropical cyclones, each `true` when drawn; `sectionShown` (a GRIB2, NetCDF, tropical cyclone or surface analysis dataset is loaded) and `cycloneSwitchesShown` (a tropical cyclone is). |
| `set_weather_display` | Yes | Sets **Weather** switches of **Display controls**, as their toggles do; an omitted argument is left as it is, and all are kept after a restart. The switches apply to every weather dataset whether or not the section shows. Returns what `get_weather_display` returns. |
| `get_tide_display` | No | Returns SoundCharts' tide prediction state: `tideStations` (the **Tide stations · predicted** live feed is on the map and shown), `currentStations` (the **Current stations · predicted** live feed, with `currentStationsInView` and `currentStationsDrawn`, which leaves out stations S-111 covers), `usePredictions` (**Use tide predictions where there's no S-104** in Mariner Settings) and `predictionState` (`off`, `loading`, `in_use` or `no_station_list`), `stationsInView` (stations in view at 1:500,000 and larger) and `stationsDrawn` (after thinning to 40 px and leaving out stations S-104 covers at the view time), and `stationList`: `present`, `provider`, `date`, `tideStations`, `currentStations`, `stale` (the station list mirror, or NOAA when the mirror can't be reached, has newer data, or the list is over 12 months old when it can't check), `activity` (`idle`, `loading`, `downloading` or `checking`), `downloadingFrom` (`mirror` or `noaa` while downloading), download progress (from NOAA only), `upToDate` (the last refresh found nothing newer on the mirror, so kept the list) and `lastError`. |
| `set_tide_display` | Yes | Sets `tideStations`, `currentStations` and `usePredictions`: the first two subscribe to or unsubscribe from the live feed in the Library's **Live feeds**, the last is the setting; an omitted one is left as it is, and all are kept after a restart. A feed turns on once its entry has loaded, a moment after the call, so read `get_tide_display` again to see it. Turning either on with no station list cached starts its download: from the mirror of NOAA's catalogue in a few seconds, or from NOAA in about 10 minutes when the mirror can't be used. `refreshStationList: true` refreshes it, keeping the list when the mirror has nothing newer. Returns what `get_tide_display` returns. |
| `get_bathymetry_display` | No | Returns the **Bathymetry** section of **Display controls**: `reliefShading` (a hillshade over the S-102 depth bands, off by default), `true` when drawn; `sectionShown` (an S-102 dataset is loaded). |
| `set_bathymetry_display` | Yes | Sets **Bathymetry** switches of **Display controls**, as their toggles do; an omitted argument is left as it is, and all are kept after a restart. The switch applies to every S-102 dataset whether or not the section shows. Returns what `get_bathymetry_display` returns. |
| `get_aml_display` | No | Returns the **Additional Military Layers** section of **Display controls**: `products` (every AML product, loaded ones first, with `code`, `name`, `visible`, `cellCount` and `shownCount`), `followScaleBands`, the `scaleDenominator` the bands were applied at, `clbChipShown` (the "AML · CLB not used for depth checks" chip) and `sectionShown` (an AML cell is loaded). |
| `set_aml_display` | Yes | Sets the **Additional Military Layers** switches, as their checkboxes do: `products` maps product codes (`CLB`, `ESB`, `LBO`, `SBO`, `MFF`, `RAL`, or `3.0` for the AML 3.0 integrated product) to `true` or `false`, and `followScaleBands` turns **Follow AML scale bands** on or off. An omitted switch is left as it is, and all are kept after a restart. A product switch hides whole cells without changing their Datasets rows; an unknown code is rejected and nothing changes. Returns what `get_aml_display` returns. |
| `list_notifications` | No | Lists the notifications on screen, oldest first: `id`, `severity`, `title`, `message`, `createdUtc`, `persistent`, their action labels and, for an error that has a [code](error-codes.md), `errorCode`. |
| `dismiss_notification` | Yes | Dismisses the notification with `id`, or all of them (`all`, the default), as the close button does. Returns the ids dismissed, or `notification_not_found`. Useful before a screenshot. |
| `get_recent_logs` | No | Returns the viewer's recent log messages, as the **Logs** tab shows them, without `--log-file`: each entry's `sequence`, `time`, `lastTime`, `level`, `area` (`Library`, `SECOM`, `Updates`, `AIS`, `Datasets`…), `category`, `message`, `exception` and `count` (identical consecutive messages collapse into one entry). `minLevel` is `debug`, `information` (default), `warning` or `error`; `limit` keeps the newest (default 200, at most 1000); `afterSequence` returns only newer entries, so you can poll with the previous call's `lastSequence`; `search` filters by text. Also returns `matched`, `truncated`, `captureLevel` (`debug` while the tab's level filter is **Everything, Debug included** or with `--verbose`) and `capacity`. The home directory shows as `~`. |

### Navigational warning tools

SoundCharts only.

| Tool | Changes state | What it does |
|---|---|---|
| `list_navigational_warnings` | With `scope` | Lists every navigational warning part in the loaded S-124 datasets, as the **Navigational warnings** panel does, including text-only parts that have no location and draw nothing on the map. Returns the panel's `time` (`view_time` or `now`) and `statusTime`, the counts `inForce`, `notInForce` and `textOnly`, `hasSources`, `loading`, the panel's in-map `mapNote`, and `warnings` in dataset order. Each has its `datasetId` and `featureId`, `label` (series and number), `series`, `number`, `type`, `generalType`, `area`, `locality`, `issuer`, `published`, `status` at `statusTime` (`in_force`, `not_yet_in_force` or `ended`, judged with every loaded warning, so cancellations and in-force bulletins count), `statusReason` (`validity`, `cancellation_date`, `cancelled`, `not_in_bulletin` or `bulletin_replaced`; null while in force), `endedBy` (the cancelling warning or the in-force bulletin, such as `NAVAREA X 110/26`) and `statusReasonText` ("Cancelled — not in in-force bulletin NAVAREA X 110/26", as the Warning card says; the panel row shortens it to "Not in bulletin NAVAREA X 110/26"), `geometry` (`point`, `curve`, `surface` or `none`), `textOnly`, `bounds`, `validity` ranges, message `languages`, `selected`, `new` (the row shows NEW: received less than 24 hours ago, or marked new since, its card not opened, and the NEW filters let it show; never for a file opened directly), `newReason` (`new`, `opened`, `expired`, `baseline`, `published_earlier`, `not_observed`, `no_source`, `filtered_age` or `filtered_distance`), `receivedAt`, `newUntil` (when NEW ends unless the card is opened first), `openedAt`, `classification` (`on_chart`, `off_chart` or `information`; S-98 §12.12.2) and `sourceId`. Also returns the `new` count (the summary's "N new" and the rail badge), `newFilter` (`receivedWithinHours` and `withinNauticalMiles`, null when off), `canRefresh`, and `sources`: each Library source of the listed warnings with its `id`, `name`, `receivedAt` (when it last answered), `stale` (its latest refresh failed), `refreshing` and the group `header` ("AMSA · 07:40" or "AMSA · 07:40, stale"), and `bulletins`: the latest in-force bulletin of each series published by `statusTime`, with its `series`, `label`, `published`, `noMessageOnHand`, the numbers it `listed`, the listed numbers that aren't loaded (`notReceived`, S-124 §9.2.2) and the panel's `notReceivedText`. While **Check route** is on (`set_check_mode`), `routeScopeAvailable` is true, `routeName` names the checked route, `onRoute` counts the parts with a finding on it, and each part has a `route`: its `relation` (`crosses`, `near` or `off`), the route check's S-124 `findingId` (for `select_finding`), `group` and `status` at the ETA (`in_force`, `not_in_force` or `cancelled`), the `eta` (`atEta` false when the route has no speed and the view time is used), the zero-based `legIndex` and `endLegIndex` where the route meets and leaves it, and the row's `text` ("On route · 06:08", "Near route · 06:19"). Pass `scope` to set the panel's scope first, as its **All N | On {route} M** control does: `route` lists only the parts on or near the route (every part with a finding, whatever its group) and needs Check route on; `all` lists every part. The result's `scope` says which is shown. |
| `mark_navigational_warnings_new` | Yes | Marks every navigational warning received at or after `since` (ISO-8601) NEW again, for a watch handover, as the panel's **Mark new since** does. Each stays NEW until its card is opened or 24 hours pass. Returns what `list_navigational_warnings` returns. |
| `select_navigational_warning` | Yes | Selects the part `featureId` of dataset `datasetId` in the **Navigational warnings** panel, as clicking its row does: **Object Information** opens on its Warning card and, when the part has a location and is in force, the map frames and highlights it. A part that isn't in force leaves the map where it is, and a text-only part shows the in-map note "… has no location, so nothing is drawn for it." Clears a search or filter that hides the row. Returns what `list_navigational_warnings` returns. |
| `refresh_navigational_warnings` | Yes | Reads the SECOM services and online feeds that supplied the listed warnings again, as the panel's **Refresh** does, or only `sourceId`, as a stale group's **Retry** does, through the Library's refresh and sync. Returns at once with what `list_navigational_warnings` returns; poll it until the sources stop `refreshing`. Fails when the warnings only come from files opened directly. |
| `get_warning_cards` | No | Lists the Warning cards **Object Information** shows: one card for a lone warning, or one per warning part when a pick hits several (`isList`), points before lines before areas, then by number. Each card has its `datasetId`, `featureId`, `label`, `type`, `status` at the view time, `statusReason` and `statusReasonText` (the reason line under the header, such as "Cancelled by NAVAREA X 104/26"), `open`, `collapsible`, `previewed`, `canZoom`, `new` (the header shows NEW), `notForNavigation` (the footer shows NOT FOR NAVIGATION, from the dataset's exchange-set metadata), and the `links` in its text: each warning number that names a listed warning, with that warning's `datasetId`, `featureId` and `label`. Each card also has its `classification` (`on_chart`, `off_chart` or `information`), or null when its part isn't listed and the card shows no control. While **Check route** is on and the warning crosses or is near the checked route, each card has its `route` row: `relation` (`crosses` or `near`), the S-124 `findingId`, the zero-based `legIndex` and `endLegIndex`, and the row's `text` ("Crosses route · leg 3 → 4", or "Crosses route on 2 legs" when the route meets it on several legs); null otherwise. Selecting the row (`ui_invoke` on `PickReport.WarningCard.RouteFinding`) selects that finding in the Routes panel's **Findings** list and brings the list forward; `select_finding` with `findingId` selects it without moving the panels. `otherHits` lists the other features shown as rows below the cards. Open a collapsed card with `ui_invoke` on its `PickReport.WarningCard.Header`, and zoom with `PickReport.TextCard.ZoomTo`. |
| `set_navigational_warning_classification` | Yes | Classifies a warning's relevance to the route, as the classification menu on its **Navigational warnings** row or the control on its Warning card does (S-98 §12.12.2): `classification` is `on_chart` (the default; drawn while in force), `off_chart` or `information` (neither is drawn, nor are their areas and texts, except while the card is open). Takes the part's `datasetId` and `featureId`; the classification covers the whole warning and is kept across restarts and refreshes, keyed by series and number with the year. Off-chart and information warnings stay listed, and route checks still report them, tagged with the classification. Returns what `list_navigational_warnings` returns. |
| `set_navigational_warning_display` | Yes | Sets how the map draws S-124 warnings; an omitted argument is left as it is, and both are kept after a restart. `showNavigationalWarnings` is the **Navigational warnings** switch in **Display controls** (S-98 §6.1.1, §12.12.2): off, the map draws no warning at all, not even the open card's, and no warning pick highlight, while the panel, cards and route findings keep working. `showNotYetInForce` is the display setting **Show warnings not yet in force**, as its check box in the map's **Display Settings** does. Off, the map draws only warnings in force at the view time; on, it also draws a warning not yet in force from its publication time until it starts. Ended and cancelled warnings are never drawn, and the warning on the open Warning card always is. Returns what `list_navigational_warnings` returns. That result also reports the switch as `showNavigationalWarnings`, the setting as `showNotYetInForce`, the view time the map draws at as `drawTime`, and for each part `drawn` (the map draws it now: in force, or not yet in force and published while the setting is on, or its Warning card is open; ended and cancelled parts aren't drawn, S-98 §12.12) and `drawnForCard` (drawn only because its card is open). |
| `follow_warning_link` | Yes | Follows the link `text` (such as `106/26`; `occurrence` picks among repeats, default 1) in the open card, or in the card `datasetId`/`featureId`, as clicking it does: the linked warning is selected in the **Navigational warnings** panel and its card opens. Returns what `get_warning_cards` returns. |
| `preview_warning_card` | Yes | Previews the part `featureId` of `datasetId` on the map with the pick highlight, as pointing at its card does when a pick hits several warnings; omit `featureId` to end the preview. Returns what `get_warning_cards` returns. |

### Watch tools

The shore watch tools (`list_watch_areas`, `add_watch_area`, `list_encounters`,
`list_reports`, `answer_report`, `list_anchored` and `tag_vessel`) are
SoundCharts only: they read and change the shore watch that the **Watch** panel
shows while AIS is on. The chart compliance tools
(`get_compliance_violations`, `list_compliance_zones` and
`set_compliance_rules`) work in **both SoundCharts and `s100 mcp serve`**, over
loaded S-101, S-122 (Marine Protected Area) and S-124 (Navigational Warning)
datasets (`list_compliance_zones` works even with no AIS feeds active). All of
them live in `EncDotNet.S100.Mcp` over `EncDotNet.S100.Tracking.Watch`.

A result's `mine` is true when the item is in your sectors: the sectors you
ticked in the **Areas** tab or, in an area with none ticked, the whole area.
Only those count on the tabs. Vessels are given as `id` (such as
`ais:235012345`), `mmsi` and `name`.

| Tool | Changes state | What it does |
|---|---|---|
| `list_watch_areas` | No | Lists the areas, as the **Areas** tab does. Each has its `id`, `name`, the charted feature it was made from (`source`: `datasetId`, `featureId`, `featureType`; null for a drawn area), its close-approach `limits` (`preset`: `harbour`, `standard`, `coastal` or `custom`, `maxCpaMetres`, `maxTcpaMinutes`), `bounds`, `sectors` (each with `mine`), `hasMySectors` (false when the whole area is yours) and `reportingLines`. A line has its `positions`, `fromPoint` (made from a calling-in point's position and orientation, drawn dashed), `directions` (degrees true), `trafficFlow`, who must report (`minimumLengthMetres`, `shipTypes`; with neither, every vessel), `overdueAfterMinutes`, `callSign`, `channels` and `source`. `includeGeometry` adds each area's `outlines`. Also returns `watching` (AIS is on) and `quietServicePairs`. |
| `add_watch_area` | Yes | Adds an area, as **Watch this area** on a picked feature or **New area** does. Give `featureId` (and optionally `datasetId` and `featureType`) of a charted VTS area, ship reporting service area, anchorage, fairway or TSS part, or a drawn `polygon` (`[[lat, lon], …]`, at least three corners) with an optional `name`. The calling-in points charted in the area become its reporting lines. Its limits are the ones the charted water suggests unless you pass `limits` (`harbour`, `standard` or `coastal`). The area is saved and watched whatever the view shows. Returns `added` (false when the feature was already watched; that area is returned) and the `area`, as `list_watch_areas` returns it, with its outlines. Returns `watch_feature_not_found` when no loaded chart has such a feature with a surface. |
| `list_encounters` | No | Lists close approaches between vessels, as the **Encounters** tab does: pairs whose closest approach falls inside an area and is nearer and sooner than its limits (the tightest where areas overlap), alerting first, then the closest. Each has its two `vessels`, `areaId`, `sectorId`, `mine`, `state` (`pending_alert`, `alerting`, `pending_clear` or `clear`), `alerting`, `quiet` (`none`, `service_craft` or `ignored`), `triggeredAt`, `rangeMetres`, `cpaMetres`, `tcpaMinutes`, the `closestApproach` position and the `limits`. `includeQuiet` adds quiet pairs (tug, pilot, port tender and towing pairs, and pairs you ignored), listed while dangerous; `mineOnly` keeps those in your sectors. Also returns `alertingInMySectors` (the tab's count) and the `ignored` pairs. |
| `list_reports` | No | Lists the reporting items, as the **Reports** tab does: one for each vessel that crossed a reporting line it must report on, oldest first. Each has its `id`, the `vessel`, area, line, sector and `place`, `mine`, `state` (`due`, then `overdue` after `dueBy`; `reported` or `not_required` once answered), `open`, `crossedAt`, `dueBy`, `answeredAt`, the crossing `position`, `courseDegrees` and the side it came `from`. `state` filters: `all` (the default), `open`, `due`, `overdue`, `answered`, `reported` or `not_required`; `mineOnly` keeps those in your sectors. Also returns `overdueInMySectors` (the tab's count). Items aren't kept after a restart. |
| `answer_report` | Yes | Answers the item `id` with `answer` `reported` or `not_required`, as its **Reported** and **Not required** buttons do. An answered item can be answered again to correct it. The answer goes in the traffic log. Returns the item as `list_reports` does, or `report_not_found`. |
| `list_anchored` | No | Lists the vessels at anchor, as the **Anchored** tab does. Each has the `vessel`, area and sector, `mine`, `anchorPosition`, `position`, `anchoredAt`, `swingRadiusMetres` and `swingRadiusSet`, `distanceFromAnchorMetres`, `outsideByMetres`, `dragging` and `draggingSince`, the charted anchorage it's in (`inAnchorage`, `anchorageName`) or `outsideAnchorage`, and any fairway or TSS part it's in (`inFairway`, `fairwayName`). `mineOnly` keeps those in your sectors. Also returns `alertingInMySectors`: those in your sectors that are dragging, outside an anchorage or in a fairway. |
| `tag_vessel` | Yes | Sets the tags and note of the vessel `mmsi`, as its tag editor does. `tags` are tag ids or names (such as `dg`, `watch` or `Pilot required`) and replace the vessel's tags; a name no tag has makes a new tag of your own. `note` sets the note (`""` removes it). `expiry` is `end_of_shift` (the default), `twelve_hours` or `never`. An omitted argument keeps what the vessel has; `clear` removes its tags and note. Returns the vessel's `tags`, `note`, `expiry` and `expiresAt`, the tags made for this call (`created`) and every tag there is (`available`). Automatic tags from AIS aren't set here. |
| `get_compliance_violations` | No | Both hosts. Lists active chart-driven compliance violations (COLREGs TSS wrong-way and oblique crossing, separation zone incursion, speed limits, prohibited or restricted areas, anchoring/fishing prohibitions, dimension limits, and active S-124 navigational warnings), worst severity first. Optional filters: `scope` (`all`, `watch_areas` or `fleet`), `fleetId`, `watchAreaId`, `ruleKind` (`tss_wrong_way`, `tss_oblique_crossing`, `separation_zone`, `speed_limit`, `entry_prohibited`, `entry_restricted`, `anchoring_prohibited`, `fishing_prohibited`, `restricted_area`, `navigational_warning` or `dimension_limit`) and `minSeverity` (`caution`, `warning` or `critical`). Returns `time`, `monitoring`, `count`, `totalActiveCount`, the active `rules` summary and `violations`. |
| `list_compliance_zones` | No | Both hosts. Lists compliance zones extracted from the loaded S-101, S-122 and S-124 datasets, including inferred `rules`, `bounds`, TSS `orientationDegrees` and `isOmnidirectional`, `speedLimits`, maximum draught/length, `restrictions`, `categories`, temporal `fixedDateRanges` / `periodicDateRanges`, and S-124 warning details (`isClosureWarning`, `navwarnTypeCode`, `warningLabel`). Works even with zero AIS feeds active. Optional filters: `bbox` (`south,west,north,east`), `kind` (`tss_lane`, `separation_zone`, `tss_crossing`, `tss_roundabout`, `precautionary_area`, `inshore_traffic_zone`, `restricted_area`, `speed_zone`, `mpa` or `navigational_warning`), `inForceAt` (ISO-8601 UTC) and `maxResults` (default 100, capped at 500). |
| `set_compliance_rules` | Yes | Both hosts. Updates chart-driven compliance monitoring rule families, tolerances and exemptions. Omitted fields keep their current values: `enabled`, `tssWrongWay`, `tssObliqueCrossing`, `separationZone`, `speedLimit`, `entryProhibited`, `entryRestricted`, `anchoringProhibited`, `fishingProhibited`, `navigationalWarning`, `dimensionLimit`, `speedLimitMarginKnots`, `defaultMpaSpeedLimitKnots`, `clearDefaultMpaSpeedLimit`, `alertCautionWarnings` and `exemptServiceCraft`. Returns the resulting compliance rule configuration. |

### Fleet tools

Both hosts provide these tools. They read and change fleets of vessels, follow
each vessel along its route over AIS and check what lies ahead of it.

- **SoundCharts** uses the fleets of the **Vessels** panel, the routes assigned
  there and the AIS inputs that are on. Changes are saved, as the panel's are.
- **`s100 mcp serve`** starts with the fleets given with `--fleet`, follows
  them over the AIS sources given with `--fleet-source`, and reads routes from
  RTZ and S-421 files. Changes last until the server stops. Over HTTP the tools
  that change something need `--allow-changes`.

A vessel's `key` is `imo:9074729`, or `mmsi:235000001` for one added without an
IMO number. Where a tool takes a `vessel`, it accepts the key, the IMO number,
the MMSI or the name.

| Tool | Changes state | What it does |
|---|---|---|
| `list_fleets` | No | Lists the fleets with their `id`, `name`, `shortLabel`, `readOnly` and `vessels`: each vessel's `key`, `name`, `imo`, `mmsi`, dimensions, draft, clearances, weather limits and notes. |
| `upsert_fleet` | Yes | Creates a fleet, or changes the one with `fleetId`: its `name`, `shortLabel` and `vessels`. `vessels` replaces the whole list; omit it to leave the vessels as they are. Returns the `fleet` and whether it was `created`. |
| `add_fleet_vessel` | Yes | Adds a `vessel` to `fleetId`, or changes the one with the same IMO number or MMSI. Values left out keep what the vessel has. Returns the `vessel` and whether it was `added`. |
| `get_fleet_status` | No | Reports every vessel of a fleet, or of all of them, heard or not. `presence` is `live`, `stale`, `silent` (was heard, isn't now) or `unheard`. Each fleet and vessel includes `activeAlertCount` and `unacknowledgedAlertCount`. Each vessel also has its last known `position`, `speedKnots`, `courseDegrees`, `headingDegrees`, `lastSeenAt` and `source`, and `binding`: `bound`, `rebound` (its IMO number now has another MMSI; see `bindingChange`) or `unbound`. `flags` names what needs attention: `draught_mismatch`, `mmsi_changed`, `no_mmsi`, `silent` or `unheard`. `sources` is empty when no AIS source is listened to. |
| `assign_voyage` | Yes | Puts a `vessel` on a `route`, in place of the one it was on: an open route's id in SoundCharts, a route file's path in `s100 mcp serve`. `clear: true` takes it off its route. Returns the voyage. |
| `get_voyage_status` | No | Reports where vessels are on their routes. `status` is `before_start`, `on_track`, `off_track`, `diverted`, `arrived`, `signal_lost` or `not_followed` (its route isn't open). Each has its leg, `crossTrackMetres`, `distanceToGoNm`, `eta`, `plannedArrival` and `delayMinutes`. `notOnARoute` lists the vessels without one. |
| `check_fleet_risks` | No | Reports what lies ahead of vessels on the rest of their routes, worst first: the `verdict`, `summary`, each check's status and the `findings`, with the codes `check_route` uses. `includeInfo: true` lists info findings too. `state` says why a vessel wasn't checked: `no_voyage`, `arrived`, `not_checked` or `failed`. |
| `get_fleet_alerts` | No | Lists active proactive fleet and voyage alerts, worst severity first then newest first. Filter by `fleetId`, `vessel`, `unacknowledgedOnly: true` or `minSeverity` (`info`, `warning` or `critical`). Returns `generatedAt`, `activeCount`, `unacknowledgedCount`, `worstUnacknowledgedSeverity` and `alerts`: each with `alertId`, `vesselKey`, `vesselName`, `fleetIds`, `kind` (`voyage_diverted`, `voyage_off_track`, `voyage_signal_lost`, `voyage_risk_added`, `voyage_risk_worsened`, `mmsi_rebound`, `voyage_delayed`, `draft_discrepancy`, `vessel_silent` or `voyage_arrived`), `severity`, `state` (`new`, `acknowledged` or `muted`), `title`, `summary`, context fields (`position`, `crossTrackMetres`, `delayMinutes`, `silentForMinutes`, `previousMmsi`, `newMmsi`, `draftDiscrepancyMetres`, `routeId`, `routeName`, `riskFindingCount`) and lifecycle timestamps. |
| `acknowledge_fleet_alert` | Yes | Acknowledges the active fleet or voyage alert `alertId` from `get_fleet_alerts`. Returns `acknowledged` (false if it was already acknowledged) and the updated `alert`. |

`check_fleet_risks` runs the areas, warnings, clearance and weather checks. Land
and charted dangers don't change under way, so it leaves them to
[`check_route`](#check-a-route). A vessel that is heard is checked from its
position; one that isn't, or that hasn't left, from the start of its route
(`checkedFrom`). SoundCharts doesn't start a check for the call: it returns the
last one it made by itself, with its time in `checkedAt`.

`changes` lists what is new (`added`), worse (`worsened`) and gone (`resolved`).
SoundCharts compares with the findings you last reviewed, or with those of the
first two minutes it followed the voyage, and `s100 mcp serve` with the call
before for the same vessel and route. It's null when there is nothing to compare
with.

Errors: `fleet_not_found`, `fleet_vessel_not_found`, `fleet_alert_not_found`
and, in SoundCharts, `route_not_found`.

### Tide tools

Both hosts provide these tools. They read the offline tide station catalogue
that [`s100 tides update`](cli.md#tides-update) downloads from NOAA CO-OPS,
and need no network. `s100 mcp serve` takes another catalogue with
`--tide-catalogue`. SoundCharts reads its own station list,
`tide-stations.json.gz` beside its settings (or under `--data-dir`), the one
**Use tide predictions where there's no S-104** reads. Without a catalogue,
both tools return `tide_catalogue_not_available`, whose `hint` says how to
get one.

| Tool | Changes state | What it does |
|---|---|---|
| `list_stations` (kind `tide`) | No | Lists tide stations within `radiusMeters` (default 50,000) of `latitude` and `longitude`, or in a box (`south`, `west`, `north`, `east`), nearest first, up to `limit` (default 10, at most 500). Each station has its `id`, `name`, `type` (`tide`), `kind` (`harmonic` or `subordinate`), `position`, `distanceMeters`, `datums` (heights above `datumsReference`, MLLW where the station has it), `predictableDatums`, and for a subordinate station `referenceStationId`, `referenceStationName` and `offsets` (`highMinutes`, `lowMinutes`, `heightAdjustment`, and `highFactor` and `lowFactor` or `highOffsetMeters` and `lowOffsetMeters`). `catalogue` gives the `provider`, `date`, `ageDays`, `stale` (over 12 months old) and `stationCount`. `truncated` is `true` when more stations matched than `limit`. |
| `predict` (kind `tide`) | No | Predicts the astronomical tide at a `station` (id or name), or at the nearest station within `radiusMeters` (default 10,000) of `latitude` and `longitude` that can be predicted on the datum. `from` and `to` set the window (default: now, rounded down to the step, for 24 hours; at most 366 days). `mode` is `series` (default: heights every `stepMinutes`, default 30, at most 2,000), `extremes` (highs and lows, to the minute) or `both`. `datum` is `MLLW` (default), `MLW`, `MSL`, `MHW`, `MHHW`, `LAT` or `HAT`; subordinate stations are MLLW only. Returns the `station` (with `kind`, `referenceStationId` and `distanceMeters`), `kind: "prediction"`, the `datum` and its S-100 `verticalDatum` code, `series` and `extremes` with UTC times and heights in metres above the datum (positive up), `method` for a subordinate station, `caveat` and `catalogueDate`. |

Errors: `tide_station_not_found` (with up to ten `candidates` when a name
matches several stations), `no_tide_station_near`, and
`tide_datum_not_available` (with the datums the station has).

A prediction leaves out wind, pressure and river flow, which can move the
water 0.5 m or more. Quote `caveat` ("Astronomical tide only, not a
forecast.") with any value. Predictions aren't S-104 and aren't for
navigation.

### Tidal current tools

Both hosts provide these tools too. They read the current stations in the
same catalogue as the [tide tools](#tide-tools); a catalogue downloaded
before current stations were added has none, and `s100 tides update` adds
them. NOAA lists each depth bin at a current station as its own station, such
as `PUG1701_33`.

| Tool | Changes state | What it does |
|---|---|---|
| `list_stations` (kind `current`) | No | Lists tidal current stations within `radiusMeters` (default 50,000) of `latitude` and `longitude`, or in a box (`south`, `west`, `north`, `east`), nearest first, up to `limit` (default 10, at most 500). Each station has its `id`, `name`, `type` (`current`), `kind` (`harmonic` or `subordinate`), `position`, `distanceMeters`, `depthMeters` below the surface, `floodDirectionDegrees` and `ebbDirectionDegrees` (where the current sets, degrees true), `isRotary`, and for a subordinate station `referenceStationId`, `referenceStationName` and `offsets` (`slackBeforeFloodMinutes`, `maximumFloodMinutes`, `slackBeforeEbbMinutes`, `maximumEbbMinutes`, `maximumFloodRatio`, `maximumEbbRatio`). `catalogue` is as for `list_stations` (kind `tide`), with `currentStationCount`. |
| `predict` (kind `current`) | No | Predicts the astronomical tidal current at a `station` (an id, NOAA's id without its depth bin, or a name; the last two take the shallowest bin), or at the nearest station within `radiusMeters` (default 10,000) of `latitude` and `longitude`, the shallowest bin where several share a place. `from` and `to` set the window as for `predict` (kind `tide`). `mode` is `series` (default: every `stepMinutes`, default 30, at most 2,000), `events` (slacks and maxima, to the minute) or `both`. Returns the `station` (with `kind`, `referenceStationId`, `distanceMeters`, `depthMeters`, flood and ebb directions and `isRotary`), `kind: "prediction"`, `unit: "kn"`, `series` (`time`, `speedKnots`, `directionDegrees`, `phase`: `flood` or `ebb`), `events` (`time`, `kind`: `slack_before_flood`, `max_flood`, `min_flood`, `slack_before_ebb`, `max_ebb` or `min_ebb`, `speedKnots`, and `directionDegrees` except at slack), `method` for a subordinate station, `caveat` and `catalogueDate`. Times are UTC. |

Errors: `current_station_not_found` (with up to ten `candidates` when a name
matches several stations), `no_current_station_near` and
`current_station_not_predictable`.

Wind and river flow change real currents, and the strongest stream in a pass
can be away from the station. Quote `caveat` ("Astronomical tidal current
only, not a forecast.") with any value. Predicted currents aren't S-111,
aren't for navigation and aren't used in route checks.

### Predicted values in sampling

Where the host has tide predictions on (SoundCharts' **Use tide predictions
where there's no S-104**, or `s100 mcp serve --tide-predictions`),
`sample` for water level (`S-104`) falls back to a
prediction where no S-104 dataset covers the point and time: the station
nearest by water within 10 km, as the route check uses. The result's
`datasetId` is `tide-predictions`, its `value` is a `water_level_station`
sample (height on the station's chart datum, with a trend from the rise over
the hour round it), and it adds a `source`:

```json
"source": {
  "kind": "prediction",
  "station": { "id": "9447130", "name": "SEATTLE (Madison St.), Elliott Bay", "type": "tide", "kind": "harmonic", "referenceStationId": null, "distanceMeters": 420 },
  "verticalDatum": 12,
  "caveat": "Astronomical tide only, not a forecast.",
  "catalogueDate": "2026-11-12T00:00:00+00:00"
}
```

A value from a loaded dataset has no `source`. A `series` query is predicted
at each instant; a `range` query every 30 minutes, at most 2,000 heights.
With predictions off, the S-104 error stands.

With predictions on and no station in reach, `sample` returns
`no_station_within_reach` rather than `no_dataset_covers_point`, so an agent
can tell "out of every station's reach" from "nothing loaded here". It carries
the `quantity` (`water_level` or `current`), the `reachMeters` that applies,
and the `nearestStation` that can be predicted: its `id`, `name`, position,
`distanceMeters`, and `distanceByWater` (false when it's a straight line,
past 20 km). An S-104 or S-111 error that says more, such as
`time_out_of_range` or `no_data_at_point`, still stands. Along a `polyline`,
each sample out of reach has this `error`.

```json
{
  "code": "no_station_within_reach",
  "message": "No current station is within reach of 48.399, -122.587: the nearest, Deception Pass (Narrows) (PUG1701_33), is 4.8 km away by water, beyond the 2 km a current station reaches. Load an S-111 dataset that covers the point, or predict at the station with predict (kind current).",
  "quantity": "current",
  "reachMeters": 2000,
  "nearestStation": { "id": "PUG1701_33", "name": "Deception Pass (Narrows)", "latitude": 48.4065, "longitude": -122.6431, "distanceMeters": 4790, "distanceByWater": true }
}
```

The same switch fills S-111 gaps, with a much shorter reach.
`sample` for current (`S-111`) falls back to the
predicted tidal current at the current station nearest by water within
**2 km**, the shallowest bin where several share a place. Tide heights change
slowly over 10 km, but tidal currents don't: a station in a narrows such as
Deception Pass says little about the open water either side of it, so a point
farther than that from every current station returns
`no_station_within_reach`. Change the
reach with `s100 mcp serve --current-station-reach <metres>` (or, in code,
`RouteCheckSourceOptions.MaxCurrentStationDistanceMeters`). The tide-station
reach stays 10 km.

The `datasetId` is `current-predictions`, the `value` is a
`surface_current_station` sample (speed in m/s and knots, and the direction
the current sets toward), and `source` names the station with
`type: "current"`, no `verticalDatum`, and the caveat "Astronomical tidal
current only, not a forecast." It also adds a `confidence` that falls with the
station's distance, and a `note` to quote with the value:

| `confidence` | Station distance |
|---|---|
| `high` | 500 m or less |
| `medium` | 500 m to 1 km |
| `low` | more than 1 km |

```json
"source": {
  "kind": "prediction",
  "station": { "id": "PUG1701_33", "name": "Deception Pass (Narrows)", "type": "current", "kind": "harmonic", "referenceStationId": null, "distanceMeters": 1480 },
  "verticalDatum": null,
  "caveat": "Astronomical tidal current only, not a forecast.",
  "catalogueDate": "2026-11-12T00:00:00+00:00",
  "confidence": "low",
  "note": "Predicted at Deception Pass (Narrows), 1.5 km away by water. Tidal currents change over short distances, most of all either side of a narrows: the current here may differ a lot."
}
```

A tide prediction's `source` has no `confidence` or `note`. The reach doesn't
yet check that the way by water stays in the station's channel: a station just
inside a narrows still reaches the open water at its mouth.
`check_route` doesn't use predicted currents.

### Library tools

SoundCharts only.

| Tool | Changes state | What it does |
|---|---|---|
| `list_library_sources` | No | Lists the Library. Each collection (top-level node) has its kind tag (`DIR`, `ZIP`, `WEB`, `AWS`, `LIST`, `FEED`, `SECOM`, `JSON` or `S-128`), item count and status line. Each source has its index state, `indexedAt` (how old a cached online catalogue is), URL (shared-feed tokens masked), item counts by state unless `counts: false`, for a source kept downloaded its last `sync` (objects local and listed, downloaded, pruned, failed, bytes needed when too large), and `showOnMap`. |
| `query_library_items` | No | Finds Library datasets, paged (`page`; `pageSize` 1 to 500, default 50). Filters: `sourceId` (collection or source), `states` (`online`, `local`, `loaded`, `on_pan`, `update`, `expired`, `missing`, `listed`), `validAt` (`view_time`, as the Library's valid-at-view-time toggle does, or an ISO 8601 time: data whose run or time coverage includes it), `spec`, `text` (as the Library filter box), a bounding box (`south`, `west`, `north`, `east`), or a point (`latitude`, `longitude`, or the older `lat`, `lon`: what covers it, most detailed first, as tapping the map does). Each item reports `id` (`<sourceId>:<key>`), spec, state and tags as its row shows them, edition, issue date, size, bounds, local path and, for forecasts, the model, run and `validUntil`. |
| `describe_library_item` | No | Returns one item (`itemId`) with its details pane: groups of labelled fields (Forecast, Product, Coverage, Source and so on). Returns `library_item_not_found` for an unknown id. |
| `list_known_sources` | No | Lists the online catalogue directory: the curated sources and the user's own (`userAdded`), with provider, region, format, URL, edition and size support, product, pilot and not-for-navigation flags, and forecast feeds' models (cadence, horizon). |
| `add_library_source` | Yes | Adds a Library source the way the add dialogs do. Pass a known source (`knownSourceId`), a catalogue or feed `url` (including a SECOM service endpoint), or a local `path` (folder, exchange set, manifest or S-128 catalogue; `kind` overrides the guess). `sync` keeps an online source's items downloaded and current (a SECOM service also prunes). `inMapView` limits a SECOM service to the current map view. For a SECOM service, `identity` sets the MCP identity it presents and signs with (`default`, the default; `none`; or an `sc-ident:…` reference), and `wait: true` adds a service that can't be read yet (it needs a certificate or a signed request, refused the identity, has an untrusted server or can't be reached) with no datasets, scoped to `choices` or the product it is known for. It lists by itself once it can be read; the result's `waitingBecause` says why it couldn't be. `showOnMap` keeps a source's local datasets loading as you pan, under one Datasets row; it's on by default for a synced SECOM service. Call with `preview: true` first to read the catalogue and list its `choices` (NOAA states, districts and regions, USACE rivers, S-111 models, S-102 areas, manifest groups, feed or SECOM products) with sizes, and the forecast `shapes`, S-100 `resolutions` and existing `collections`. Then add with `choices` (values or labels) or `includeAll`, into `collectionId` or a new collection (`collectionName`). It only indexes; nothing is downloaded. Returns the new collection and source ids. |
| `refresh_library_source` | Yes | Re-indexes a collection or source (`id`), or the whole Library, as **Refresh** does. Waits up to `waitMs` (default 60 seconds) and reports items `added` and `removed`, items whose state `changed` (by new state, such as `update` or `expired`) and `counts` by state. |
| `library_action` | Yes | Runs `load`, `load_as_you_pan`, `download` (then load), `download_only`, `update` (newer editions or runs) or `cancel` on `itemIds`, or on items chosen with the `query_library_items` filters. `cancel` with `all: true` cancels every download. Items the action doesn't apply to are `skipped`, by state. `dryRun: true` reports the count and `bytes` without acting. `maxBytes` refuses larger downloads with `library_change_rejected`. Downloads run in the background; see `await_library_idle`. |
| `remove_library_source` | Yes | Removes a collection or source (`id`) and deletes its cached index. Downloaded files stay on disk. Requires `confirm: true`. |
| `set_library_source_options` | Yes | Turns **Keep downloaded** (`sync`) and **Show on map** (`showOnMap`) on or off for a source (`id`), or for every source in a collection, as the Library tree's menu does. For a SECOM source, `identity` sets the MCP identity it presents when the service asks for a client certificate, and signs SECOM 2.0 requests with: `default` (follows the default identity), `none`, or an identity's reference id (`sc-ident:…`). A reference that names no identity presents none; no other identity is ever tried. Options you don't pass are left as they are. `sync` applies to online sources only, and `identity` to SECOM sources only: each is rejected for a single source of another kind and skipped for a collection's other sources. A changed source re-indexes, and syncing downloads in the background (`await_library_idle`). Returns each source's `sync`, `showOnMap`, `canSync`, `changed` and, for a SECOM source, `identity`; `list_library_sources` also shows a SECOM source's `identity`. |
| `await_library_idle` | No | Waits up to `timeoutMs` (default 60 seconds) until no source is indexing, no download is running, and every dataset a `library_action` download or load opens has opened. Returns `idle`, `timedOut`, `indexing`, `loading` (datasets still to open, including those still downloading) and the running batch's progress. |

### SECOM tools

SoundCharts only. These tools work with SECOM (IEC 63173-2) data services.

| Tool | Changes state | What it does |
|---|---|---|
| `list_secom_services` | No | Lists SECOM data services from the MCP service registry: name, organisation, product, released or provisional, endpoint and area. Unusable entries (localhost, bare hosts, deleted, duplicates) are left out. `product` filters, for example `S-124`. `probe: true` checks up to 60 services and reports `Open` (readable without a certificate), `NeedsCertificate`, `OpenWithCertificate` or `CertificateRefused` (with the default identity, from `set_secom_identity`), `NeedsSecom2Search` (lists only through SECOM 2.0 signed requests: no identity is set, or the signed request wasn't accepted), `UntrustedServer` (the TLS certificate was refused: no trusted root, expired, for another host, or revoked) or `Unreachable`. Probed services also report `serverCertificate` (`SystemTrusted`, `AnchorTrusted`, `NotTrusted`, `Expired`, `WrongHost` or `Revoked`) and `serverCertificateAnchor` (for example `MCP MCC`); SECOM requests trust MCP-issued server certificates. For `AnchorTrusted`, `serverCertificateRevocation` is `NotRevoked`, or `NotChecked` when no current revocation list could be read, in which case the connection is still allowed. Add an open service with `add_library_source url=<endpoint>`. |
| `set_secom_identity` | Yes | Sets, clears (`clear: true`) or reports the MCP identity (a client certificate, as PKCS#12 or PEM with its key) that SECOM requests present to services that ask for one: subject, MRN, trust anchor, expiry, and `reference` for a stored identity. A file `path` is used for this session only and never saved. `path` can instead be a stored identity's reference id from **Settings** > **Keys & certificates** (`sc-ident:…`), which makes it the default identity: SECOM sources set to `default` present it. `signatureAlgorithm` sets what SECOM 2.0 request envelopes are signed with (`ecdsa-384-sha2` by default for P-384 keys). Keys and passwords are never returned. An expired identity is refused. After setting one, `list_secom_services` with `probe` reports `OpenWithCertificate` or `CertificateRefused`. |

### Route tools

SoundCharts only. The route tools edit the same route collection that the
**Routes** panel and route overlay show, so changes appear live. Most default to
the active route when you omit `routeId`. Waypoints are addressed by zero-based
`index`, and legs by zero-based `legIndex`; leg `i` joins waypoint `i` to
waypoint `i+1`. The fields follow the S-421 model, so a route maps onto S-421
GML directly.

A route needs only waypoints. Its **passage** holds optional route-level
values: draft, squat allowance, speed, departure, required UKC and cross-track
limits. Each leg inherits these unless it overrides them, so changing a passage
value changes only the legs that inherit it.

Each route keeps its own undo history. Every edit a route tool makes is one
step in it, shared with edits made in the viewer, so `undo_route_edit` can
revert a drag on the map and Ctrl+Z (⌘Z) can revert a tool's edit.

There are three kinds of route:

- **Owned routes** are the ones you create. They're editable and saved
  between sessions.
- **Received routes (files)** come from a route file you open. Loading an S-421 dataset
  never adds a route by itself, however it's loaded (Datasets or Library
  panel, drag and drop, `open_dataset`, or as you pan). You open one as a
  route with **Import route…** or `import_route` (a file path or content), or
  with the Library's **Open as route** or `import_route` with `datasetId` (a
  loaded dataset). The S-421 file opens as a dataset if it isn't open yet, and
  its route lasts while the dataset is open. An RTZ file (IEC 61174 Annex S, versions 1.0, 1.1 and 1.2) opens only with
  `import_route` or **Import route…**. RTZ has no portrayal of its own, so
  the route has no dataset; it lasts until you close it, and it reopens after
  a restart while the file still exists. Received routes are read-only and
  aren't saved with your own routes. `list_routes` and `get_route` report
  `readOnly: true` and the `source` (`kind: "file"`, format, version, file, route ID,
  edition and status). RTZ gives a route no ID or edition, so an RTZ route's
  `routeId` and `edition` are null and the route is known by its file.
  Opening the same route again (the same file, or the same route ID and
  edition) selects the existing route, and a newer edition replaces it.
  Closing an S-421 route's dataset removes the route, and turns Check route
  off if it was checking it. `delete_route` on a file-backed received route closes it,
  and its dataset if it has one.
- **Provider routes** come from external `routes.provider.v1` add-ins or remote
  endpoints configured in **Routes** > **Route sources…**. They're read-only,
  drawn in Planning mode, cached offline across restarts (`source.isStale: true`
  when offline), and identified by a stable `provider:<sourceId>:<routeId>` ID
  so fleet voyage assignments, local check settings and map pins survive syncs
  and restarts. `list_routes` and `get_route` report `readOnly: true` and
  `source.kind: "provider"` with `providerId`, `providerName`, `group`,
  `category`, `tags`, `fleetIds`, `isBidirectional` and `isStale`. `delete_route`
  on a provider route fails with `route_read_only`; disable or remove the source
  instead.

A tool that would edit a received route fails with `route_read_only`, which names
`copy_route`. Only its **check settings** can change: draft, squat, required UKC and departure. These
are your values for checking the route, not route content. Set them with
`set_passage` (or `set_departure`); they apply to every leg, and they're kept
on this computer under the route ID and edition (an RTZ route's under its
file). Values in the file are the defaults. Speed and cross-track are route values, and they stay as the file
gives them.

To edit a received route, make an owned copy with `copy_route`. The copy is a
new route: it gets a new route ID, a reference to the source's route ID and
edition, edition 1 and status Planned. What the viewer's route can't hold is
kept and written back when the copy is exported in the same format: for
S-421, action points, further schedules and extension attributes; for RTZ,
further schedules, schedule details (time windows, stays, weather, fuel),
masthead heights and leg notes, forward and aft draughts, vessel details,
vendor extensions and unknown attributes. If waypoints are inserted or
deleted afterwards, the preserved schedules no longer match the route, and
export leaves them out unless you keep them in the **Routes** panel; content
tied to single waypoints is written back only while the copy has as many
waypoints as its file. `export_route` writes any route in either format. A
received route exported unchanged keeps its route ID, edition and status.
Your check settings are written only when you ask, and check results are
never exported.

RTZ and the viewer's route differ in a few ways:

- A waypoint's `leg` in RTZ describes the leg arriving at it, so leg `i` is
  read from waypoint `i+1`. Cross-track limits are nautical miles in RTZ and
  metres in the tools.
- Import reads speeds and the departure from the first calculated schedule,
  else the first manual one. A leg with no speed takes the speed its ETD and
  ETA imply. Draft is the deeper of the forward and aft draughts.
- Export writes a manual schedule with each leg's speed and the departure,
  and a calculated schedule with each waypoint's ETA when every leg has a
  speed and there is a departure.
- RTZ has no route ID, edition, description, ports, squat, channel limits,
  speed-through-water limits, safety margin or fixed waypoints. `cannotHold`
  lists the ones a route has.

A received RTZ route is always in **Planning** display mode: the route
overlay draws it, without editing handles. A received S-421 route starts in
**Native** display mode: its dataset draws it with the S-421 portrayal, and
the route overlay draws nothing.
`set_route_display_mode` switches it to **Planning**, which hides the dataset
and draws the route on the overlay, without editing handles. While Check
passage is on for the route, it's drawn in Planning mode, and the dataset stays
on with only its action points (S-421 viewing group 52270); `set_dataset_state`
reports this as the dataset's `viewingGroups`.

| Tool | Changes state | What it does |
|---|---|---|
| `create_route` | Yes | Creates an empty route and makes it the active route. Optional `name` and `id` (a GUID is generated when you omit `id`; ids must be unique). Returns the route's full state, as `get_route` does. |
| `list_routes` | No | Lists every route with its `routeId`, `name`, `waypointCount`, `legCount`, `totalDistanceNm`, `isActive`, `readOnly`, `source` (for a received route), `displayMode` (`native` or `planning`) and `isPinnedOnMap`, the collection's `activeRouteId`, `editMode` (whether the route editor is on), and `passageCardExpanded` (whether the **Routes** panel's Passage card is expanded). |
| `get_route` | No | Returns one route: `routeId`, `name`, `isActive`, `info` (name, author, description, ports, validity, vessel), `passage` (as `get_passage` returns it), `waypoints` (`index`, `lat`, `lon`, and optional `number`, `name`, `fixed`, `turnRadiusNm`), `legs`, `totalDistanceNm`, the undo state (`canUndo`, `canRedo`, `undoLabel` and `redoLabel`, for example `move waypoint`), `readOnly`, `source`, `displayMode` and `isPinnedOnMap` (as `list_routes` reports them), `passageFields` (as `get_passage` reports `fields`), and, for the active route, the selection: `selectedWaypointIndex` and `selectedLegIndex`. Each leg has its `index`, `geometryType`, computed `distanceNm` and `initialBearingDegrees`, its passage values twice (`effective`, the values that apply, and `overrides`, only the leg's own values), the rest of its S-421 navigational envelope, and `durationMinutes` when it has a speed. Once any leg has a speed, each waypoint has an `eta` and the route has `times`: `departure` (the passage departure, or the view time when none is set, with `fromViewTime: true`), `arrival`, `durationMinutes`, and `etasStopAtLeg`, the first leg with no speed. ETAs use each leg's entered speed over ground; S-111 currents aren't applied. |
| `delete_route` | Yes | Removes an owned route or closes a file-backed received route (and its dataset). Fails with `route_read_only` on a provider-managed route. Returns `routeId`, `deleted` and the new `activeRouteId`. |
| `append_waypoint` | Yes | Adds a waypoint (`latitude`, `longitude`; `lat`/`lon` also work) at the end of a route, with optional `number`, `name`, `fixed` and `turnRadiusNm`. Returns the updated route, with `water`: what the charts show at the point, as `sample` reads it (`waterMask`, `depth`). With `minDepthMeters`, or when the route has a draft (then draft + squat + required UKC, `minDepthFrom: "route"`), `water` also says whether the point is `navigable`, and if not, the `notNavigableReason` (`land`, `uncharted`, `shoal`, `hazard`, `no_depth`) and the `nearestNavigable` point to move it to. `validate: true` reports `water` without adding the waypoint (`applied: false`). |
| `insert_waypoint` | Yes | Inserts a waypoint at `index` (`0` to `waypointCount`; `0` prepends and `waypointCount` appends), splitting the leg there. Takes the same fields as `append_waypoint`, including `minDepthMeters` and `validate`, and returns `water` the same way. |
| `move_waypoint` | Yes | Moves the waypoint at `index` (`0` to `waypointCount - 1`) to a new `latitude` and `longitude` (`lat`/`lon` also work). Returns the updated route, with `water` for the new position as `append_waypoint` gives it; `minDepthMeters` and `validate` work the same way. |
| `delete_waypoint` | Yes | Removes the waypoint at `index`, merging the legs either side. Returns the updated route. |
| `set_leg_attributes` | Yes | Updates one leg (`legIndex`): its `geometryType` (`loxodrome` or `geodesic`), its passage overrides (`speedKnots`, `draftMeters`, `portCrossTrackDistanceLimitMeters`, `starboardCrossTrackDistanceLimitMeters`, `staticUnderKeelClearanceMeters`) and the rest of its navigational envelope (channel limits, safety contour and depth, minimum and maximum SOG and STW, dynamic UKC, safety margin, note; metres and knots as in S-421). Values you pass overwrite, and values you omit are unchanged. An override equal to the route's passage value isn't stored, so the leg keeps inheriting. `clear` lists parameter names to unset; clearing an override resets the leg to inherit. Returns the updated route. |
| `set_route_info` | Yes | Updates route metadata (`name`, `author`, `description`, `departurePortId`, `arrivalPortId`, `validityStart`, `validityEnd`) and vessel particulars (`vesselName`, `vesselMmsi`, `vesselImo`, `vesselCallsign`, `vesselLengthMeters`, `vesselBeamMeters`; passing any vessel field creates the vessel block). Values you pass overwrite. Returns the updated route. |
| `get_passage` | No | Returns a route's passage values: `draftMeters`, `squatMeters`, `speedKnots` (SOG), `departure`, `requiredUkcMeters`, `airDraftMeters`, `requiredAirGapMeters`, `portCrossTrackMeters`, `starboardCrossTrackMeters` and `vessel`. Unset values are left out. With no `departure`, ETAs use the view time. `fields` says what each value is: its `kind` is `checkSetting` (draft, squat, required UKC, air draft, air gap, departure) or `route` (speed, cross-track); `fromFile` is true when a received route's value comes from its file; and `readOnly` is true for a received route's route values. |
| `set_passage` | Yes | Updates a route's passage values: `draftMeters`, `squatMeters`, `speedKnots`, `departure`, `requiredUkcMeters`, `airDraftMeters`, `requiredAirGapMeters` (the route check reviews bridge spans at or below their sum), and the cross-track limits (`crossTrackMeters` for both sides, or `portCrossTrackMeters` and `starboardCrossTrackMeters`). Values you pass overwrite, values you omit are unchanged, and names in `clear` are unset. Set the vessel with `set_route_info`. On a received route only the check settings (`draftMeters`, `squatMeters`, `requiredUkcMeters`, `airDraftMeters`, `requiredAirGapMeters`, `departure`) can be set: each applies to every leg, and clearing one returns to the file's value. A route value fails with `route_read_only`. Returns the updated route. |
| `undo_route_edit` | Yes | Undoes the most recent edit to a route, whether it was made in the viewer or by a route tool. Returns the updated route. Fails with `route_history_empty` when there is nothing to undo. |
| `redo_route_edit` | Yes | Redoes the most recently undone edit. Any new edit clears what can be redone. Fails with `route_history_empty` when there is nothing to redo. |
| `select_route_item` | Yes | Selects a waypoint (`waypointIndex`) or a leg (`legIndex`), as clicking its row in the **Routes** panel does, or clears the selection when you pass neither. The map highlights the selected waypoint, or haloes the selected leg and always shows its label. Selecting makes the route active. Returns the updated route. |
| `set_passage_card` | Yes | Expands (`expanded: true`) or collapses the **Routes** panel's Passage card, as clicking its header does. Switching the active route sets it again: expanded for a route with passage values, collapsed otherwise. To open a leg's detail, select the leg with `select_route_item`. Returns `expanded`. |
| `set_route_edit_mode` | Yes | Turns the route editor on (`enabled: true`) or off, as the Routes panel's **Edit** toggle and Ctrl+E (⌘E) do. While it is on, clicks on the map add waypoints to the active route. Returns `enabled` and `activeRouteId`. Turning it on for a received route fails with `route_read_only`. |
| `set_route_pinned` | Yes | Pins (`pinned: true`) or unpins a route on the map, as the route row's eye button and context menu do. The active route is always drawn on the chart; pinning keeps additional routes drawn when switching to another active route. Works on both owned and received routes. Returns the updated route. |
| `import_route` | Yes | Opens a route file (`path`, or its `content`) as a received route, as the **Routes** header's **Import route…** does. The format comes from the file's content: RTZ 1.0, 1.1 or 1.2, or S-421. An RTZ route starts in Planning mode. An S-421 file also opens as a dataset, and its route starts in Native mode. A file that's already open, or one with the same route ID and edition, selects the existing route (`alreadyOpen: true`). A newer edition replaces it. Returns the route, now active. Fails with `route_import_failed`, whose `reason` is `not_a_route`, `unsupported_version`, `too_few_waypoints` or `older_edition`, and whose `detail` is in English with the [error code](error-codes.md). |
| `copy_route` | Yes | **Copy to edit**: makes an owned, editable copy of a received route (`routeId`, or the active route), named "{name} (copy)". The copy becomes active and opens in Edit mode, and one `undo_route_edit` removes it. Returns `keeps` and `notKept` (the Copy to edit dialog's two lists), the copy's `identity` (`routeId`, `edition`, `status`, `previousRouteId`, `previousEdition`, `kept`) and the `copy`. With `dryRun: true` it changes nothing and returns the lists and identity, with `identity.routeId` null. On an owned route it fails with `invalid_argument`. |
| `export_route` | No | **Export…**: writes a route in a `format`: `RTZ` (`version` `1.2`, `1.1` or `1.0`; 1.2 when omitted) or `S-421` (version `1.0`). Pass `includeCheckSettings: true` to also write your draft, required UKC and departure; RTZ writes the departure as a calculated schedule and the draft and required UKC on each leg. Writes to `path`, or returns the file's `content` when you omit it. Returns the `identity`, `cannotHold` (the fields of this route the format can't hold, empty when nothing is lost) and the dialog's `suggestedFileName`. |
| `set_route_display_mode` | Yes | Sets how the map draws a route (`mode`): `native` draws a received S-421 route with its dataset's own portrayal, and `planning` hides the dataset and draws the route on the route overlay. The dataset's visibility in the Datasets panel follows the mode, and turning the dataset on or off there switches the mode. Only received S-421 routes have a Native mode. Returns the updated route. |
| `set_check_mode` | Yes | Turns **Check route** on (`on: true`) or off for the active route, or for `routeId` (made active first), as the Routes panel's toggle does. The route needs at least two waypoints; without a draft only the route checks run, and the clearance parts (minimum UKC, Clearance tab, window) are absent (`hasDraft: false`) and the route keeps its normal colour. While it's on, the map colours the route by UKC state at ETA when a draft is set, Object Information folds to its edge tab, and the panel shows the verdict card and leg chips. By default it waits for the result (`wait: false` returns at once). Returns what `get_check_state` returns. |
| `get_check_state` | No | Returns what Check route is showing: `on`, `routeId`, `hasDraft` (false when the clearance check doesn't run), `clearanceChecked`, `computing`, `stale` (the result is being recomputed after an edit, so the route draws grey and dashed), and the verdict card: one verdict over every check, worst first, as `verdictKind` (`must_review`, `data_ends`, `check` or `clear`), `verdictTone`, `verdictTitle` (naming the worst finding, such as "Crosses drying ground", or without a draft "2 to review"), `verdictSubtitle`, the `summary` rows (`clearance`, `route`, when S-124 warnings were checked `warnings`, and while a weather forecast is loaded `weather`, each with `text`, `chip`, `chipTone`, a `link` such as "+ Add draft" and its `tooltip`, which on the weather row names the limits in use) and the `footer`. `verdict` is the clearance band (null without a draft), the `confidence` reasons and the verdict card's `confidenceText` (for example "Vertical datums unconfirmed: depth and water level may not share a reference"), `minUkcMeters` and `minUkcLeg`, any `error`, and the cursor (`cursorNm`, `cursorLatitude`, `cursorLongitude`, `cursorLeg`, `cursorEta`). It also returns the `departure` being checked (`departureIsViewTime` when the route has none) and the departure `window`: `from`, `to` and `stepMinutes` of the sweep across the S-104 range, the `windows` of departures that meet your settings (lower-confidence ones included) with their `confidence` caveat, `arrivalAfterDataEnds` (the departures that arrive after the S-104 data ends), `insideWindow`, `nearestMeetingDeparture`, the verdict card's `text` and its `departButton`. `windowComputing` is true while the window is swept again after an edit. `depthBasis` is what `get_depth_basis` returns, so a reported clearance also says whether the chart beside it is adjusted. Waits for a pending result unless `wait: false`. `remainingForVessel` names the fleet vessel whose remaining passage is checked after **Review findings** on its voyage, and is null for the whole route: distances then count from the vessel, legs keep the full route's numbers, and there is no departure window. For the full numbers, call `check_route`. |
| `set_departure` | Yes | Sets the route's `departure`, as dragging the Clearance tab's departure band does, or with `nearestMeeting: true` jumps to the departure nearest the current one that meets your settings, as the verdict card's **Depart {HH:MM}** does (Check route must be on). One undoable edit. Waits for the new result and window unless `wait: false`, and returns what `get_check_state` returns. |
| `set_follow_passage` | Yes | Turns **Follow passage** on (`on: true`) or off, as the Timeline header's toggle does. While it's on, the view time is pinned to the ETA at the Clearance cursor (`set_passage_cursor`), or at the minimum UKC when there's no cursor, so S-104 and S-111 show what the ship meets. Turning it on pins the Timeline; when the route has no departure, it first sets the departure to the one being checked, as one undoable edit. Turning it off leaves the view time where it is. Choosing another time (`set_view_time`, `step_time`, Go live) or turning Check route off stops it. While the map is split it sets the time of the map that was active when it was turned on (the time link moves the others), and stops when that map closes or its time is set any other way. Needs Check route on with ETAs; otherwise returns `invalid_argument`. Returns what `get_timeline_state` returns. |
| `set_passage_cursor` | Yes | Moves the Check route cursor and the ghost vessel to `distanceNm` along the checked route, as hovering a leg row does, or hides them when `distanceNm` is omitted. Returns the state, including the cursor's position and ETA. |
| `get_clearance_state` | No | Returns what the **Clearance** tab shows while Check route is on: the profile's `axis` (`distance` or `time`), `canShowTime`, `sourcesOpen`, and the readout at the cursor (`readoutSample`, the sample index in `check_route`'s `clearance.samples`; `readoutPosition`, `readoutLeg`, `depth` and `depthSource` with its cell, `waterLevel` and `waterLevelSource` with its station or grid and time step, `draftSquat`, `ukc` and `state`, such as "Meets your settings · lower confidence"). The readout's `band` (`meets_settings`, `tight`, `below_setting` or `no_data`) and `confidence` reasons are reported separately. It also returns the `sources` groups, and the `departureBand`: the `departure` beside it, the `knobFraction` (0 to 1 across the band), the `startLabel`, `middleLabel` and `endLabel` ("12:00 · S-104 ends"), `stale`, and the `segments`, each a run of departures with its `kind` (`meets_settings`, `below_setting`, `arrival_after_data_ends` or `no_data`). Without a cursor, the readout describes the minimum. Open the tab with `set_panel` `Clearance`. |
| `set_clearance_view` | Yes | Sets the Clearance profile's `axis` (`distance` or `time`; time needs ETAs) and opens or closes Sources (`sourcesOpen`), as the tab's header controls do. The cursor stays on the same sample. Returns what `get_clearance_state` returns. |
| `get_findings` | No | Returns a route's findings list, as the Routes panel's **Findings** tab shows it in Check route mode: `count`, the counts per group (`mustReview`, `check`, `info`), the `summary` (such as "2 to review", the verdict card's title without a draft), `stale` while a check is recomputing, `selectedId`, and `findings` in list order. Each finding has an `id`, a `code` (e.g. `clearance.below_setting`, `confidence.charted_depth_from_s101`, `data.water_level_ends`, or the route checks' `route_check.crosses_land`, `route_check.crosses_drying`, `route_check.land_in_corridor`, `route_check.drying_in_corridor`, `route_check.enters_prohibited_area`, `route_check.protected_area`, `data.outside_chart_coverage` and `data.datasets_not_read`; see `check_route`), its `group` (`must_review`, `check` or `info`), its `category` (`chart`, `depth`, `area`, `warning`, `clearance`, `confidence`, `data` or `weather`) and display `tag`, the `title` and `meta` line, `legIndex`, `distanceNm` (where the profile cursor moves to), a `location` (`point` or `span`, with `startNm`, `endNm` and the `path`), a `feature` reference (dataset and feature id) when one is behind it, and the `details` behind it (as `check_route`'s, plus a clearance stretch's `minimumClearanceMeters`, `requiredUkcMeters`, `marginMeters` and `minutesBelow`). An `s124` finding also has its `warning`: `number`, `title`, `locality`, `relation` (`crosses` or `near`), `status` at the ETA (`in_force`, `not_in_force` or `cancelled`; the view time when the route has no speed, see `atEta`), `from` and `until`, `validity`, `cancellationDate`, the full `text` per language, and the inline Warning card's `statusText` ("In force at 06:08", "Not in force at 06:15" or "Cancelled") and `statusReasonText` (why another warning ended it). Pass `routeId` for another route; omit it for the active route. For the checked route (`live: true`) it's the live list; otherwise the route is checked once, without changing the view. The route needs at least two waypoints; without a draft there are no clearance findings, but the route checks still run. It also reports the list's view: the `filter` chip (`all`, `clearance`, `route`, `warnings` or `weather`) and the `counts` per chip, the `merged` rows (check and info findings that share a code show once with a count; each gives its `id`, `code`, `group`, `count`, `meta`, member `ids` and whether it's `expanded`), `infoOpen` (INFO is folded by default), `expandedId`, and `warningCardId`: the selected S-124 finding, whose row is expanded into its Warning card. |
| `select_finding` | Yes | Selects the finding `id` in the checked route's list, as clicking its row or its map marker does: the map zooms to it (unless `zoom: false`) with the chip "Zoomed to finding · leg 6 → 7 · 1:31 300", and the profile cursor and ghost vessel move to it. A route-check or S-124 finding's marker gets a ring in its tone and the one pill ("{title} · {ETA}"), a span's sleeve draws wider, and the leg's corridor is filled; a clearance-check finding is outlined dashed. Selecting an S-124 finding also expands its row into the warning's Warning card, with its status at the ETA and the text clipped at 5 lines (`warningCardId`; a folded INFO group or a collapsed merged row that holds it opens); selecting another finding or clearing the selection closes it. Omit `id` to clear the selection. Needs Check route on. Returns what `get_findings` returns, whose `highlight` says what the map shows: its `kind` (`marker`, `marker_and_sleeve`, `outline` or `none`), the marker `shape` (`octagon` for must review, `triangle` for check, `circle` for info), whether a dotted `leader` runs to an off-track feature, and `corridorFilledLegs`. |
| `set_findings_view` | Yes | Sets the checked route's findings list view, as its controls do: the `filter` chip (`all`, `clearance`, `route`, `warnings` or `weather`; the verdict card's summary rows set it too), `infoOpen` to unfold or fold the INFO group (remembered per route), and `expandedId` to expand a merged row from `get_findings`' `merged` (an empty string collapses it). Needs Check route on. Returns what `get_findings` returns. |
| `get_route_weather_settings` | No | Returns Check route's weather limits, as **Settings** > **Chart display** > **Mariner Settings** > **Weather on a route** shows them: `maxWindKnots` and `maxWaveHeightMeters`, each null when off (the default). The weather check compares the loaded GRIB2 or NetCDF forecast along the route at each ETA with them; where one is off, an RTZ route's own `vesselMaxWind` or `vesselMaxWave` is used. Also the **Tropical cyclones on a route** rows: `cycloneCheckAgainstKnots` (34, 50 or 64; default 34), `cycloneReportClosestApproach` (default true), `cycloneMustReviewInsideKnots` (64, 50, 34, or 0 for never; default 50) and the `cycloneMapping` line under them. |
| `set_route_weather_settings` | Yes | Sets Check route's weather limits and tropical cyclone settings, as the Settings rows do: values you pass overwrite, values you omit are unchanged, and names in `clear` (`maxWindKnots`, `maxWaveHeightMeters`) are turned off. A limit must be positive. Narrowing `cycloneCheckAgainstKnots` past `cycloneMustReviewInsideKnots` moves that in too, and a `cycloneMustReviewInsideKnots` outside the radius checked against is refused. They're kept with the mariner settings, not with a route, and after a restart; a change re-runs an open route check. Returns what `get_route_weather_settings` returns. |
| `get_measure` | No | Returns the measure tool: `active`, the `geometry` (`rhumb` or `greatCircle`), the `earthModel` (`wgs84` and the card's text), the `phase`, the path's `points`, and per leg the `from` and `to` positions (decimal degrees and the app's text), `distanceMetres`, `distanceNm`, `bearingDeg` and `reverseBearingDeg`, all unrounded. Also the `selectedLeg`, `totalMetres` and `totalNm`, and the measure `card`'s values as displayed. |
| `set_measure` | Yes | Turns the measure tool on and sets its `points` (each a position string the card accepts, `{latitude, longitude}` (or `{lat, lon}`) or a `[lat, lon]` pair; an empty array clears the path), its `geometry` (`rhumb` or `greatCircle`, remembered per user) and the `selectedLeg` its card shows. Returns what `get_measure` returns. Frame the result with `set_viewport` for a capture. |
| `set_range_bearing` | Yes | Turns the **Range & bearing** map tool on (any other map tool goes off) and sets what it's given, as typing on its card does. `origin` is a position string the card accepts (`32°35.224'S 061°17.710'E`, `-32.587, 61.295`), `{latitude, longitude}` (or `{lat, lon}`) or a `[lat, lon]` pair. `range` is metres as a number, or a string with a unit (`2,000 km`, `1079.9 NM`, `1.2 mi`, `500 m`; a bare `M` is refused); a string without a unit is in the Distance unit setting. `bearing` is degrees true. A given range or bearing is locked, and with an origin, range and bearing the end is fixed. `geometry` (`rhumb` or `greatCircle`, remembered) sets how the bearing line runs and the end is computed; the range ring and `rings` (`{interval, count}`, or `false` to turn them off) are geodesic circles either way. Returns what `get_range_bearing` returns. |
| `get_range_bearing` | No | Returns the Range & bearing tool: `active`, `phase` (`placing_origin`, `following` or `fixed`), `geometry`, the `origin` and `end` (decimal degrees and the card's text), `rangeMetres`, `rangeNauticalMiles`, `bearingDegrees`, `rangeLocked`, `bearingLocked`, `reverseBearingDegrees` (on a great circle not the bearing + 180°), the `rings` and the `earthModel` with its `earthRadiusMetres`. Values are unrounded; the card shows them rounded. |
| `set_cross_section` | Yes | Shows a depth cross section between `a` and `b` (each a position string, `{latitude, longitude}` (or `{lat, lon}`) or a `[lat, lon]` pair), or changes the one shown: draws the line on the map and opens the **Cross section** tab. An end you omit stays; the first call needs both. With an active route that has a draft, `draft`, `squat` and `required_ukc` (metres) replace the route's values for this section; without one, `needed_depth` replaces the Safety Depth. The wrong kind is refused and changes nothing. `reset` true drops the values set before. Doesn't turn the map tool on. Returns what `get_cross_section` returns. |
| `get_cross_section` | No | Returns the cross section shown, once it's worked out: `shown`, `toolActive`, the ends `a` and `b`, `lengthMetres`, `bearingDegrees`, the `time` (the active map's view time), the `need` (`neededDepthMetres`, its `source`: `crossed_leg`, `deepest_leg` or `safety_depth`, and its parts), `navigableWidthMetres` (the longest single stretch; 0 when none is deep enough, null outside the water-level data), `isAtLeast`, `navigableWidthLessUncertaintyMetres`, `shortfallMetres`, `deepestDepthMetres`, the `stretches`, the `dangers` within 50 m of the line, the `waterLevel` (whether it's applied and why not, predicted, high and low water for the day), `sampleSpacingMetres` and `depthDatasets`. The line is a geodesic, so `sample` along the same two vertices, which runs on a rhumb line, can read neighbouring grid cells; `sample_cross_section` runs on the same geodesic. See [Depth cross sections](cross-section.md). |
| `clear_cross_section` | Yes | Closes the cross section shown, as **Close section** does: removes its line and its tab. Does nothing without one. |

A typical sequence:

1. `create_route` makes a new active route.
2. `append_waypoint` and `insert_waypoint` lay down the geometry. Use the query
   tools, such as `sample`, `nearest_features` and `list_datasets`, to check
   each leg.
3. `move_waypoint` and `delete_waypoint` refine it, and `undo_route_edit`
   steps back.
4. `set_passage` sets the draft, speed and other values every leg inherits,
   and `set_leg_attributes` overrides them on a leg and sets its geometry type
   and navigational envelope. `set_route_info` sets the metadata and vessel
   particulars.
5. `get_route` or `list_routes` reads back the result.
6. `set_check_mode` turns on Check route to see the verdict on the map and
   in the panel, and `check_route` returns the numbers behind it.
7. `get_findings` lists what to review, check or note along the route, and
   `select_finding` zooms the map to one and moves the profile cursor there.

### Test tools

SoundCharts registers these tools only when it starts with `--mcp-test-hooks`.
Use them for scripted testing only: the `ui_*` tools can do anything a user can
do.

| Tool | Changes state | What it does |
|---|---|---|
| `set_test_clock` | Yes | Adjusts operational time: the now that vessels, alerts, own ship, routes, forecasts and warnings follow. Certificates, downloads, logs and notifications keep real time. `now` jumps to a time, so own ship stays where it is. `advance` (such as `+1h`) lets time pass, so own ship moves; a negative offset sets the clock back. `freeze` stops the clock or lets it run, `rate` sets its speed (`4` is four times as fast), and `reset` returns to the real time. Returns `now`, `frozen`, `offsetSeconds` and `rate`. |
| `ui_tree` | No | Lists the UI as an accessibility client sees it: one root per window and open popup (`kind` `window` or `popup`, such as context menus and flyouts), each a tree of elements. Each element has a `ref` (such as `e12`, valid while the element stays on screen), `id` (its automation id, such as `Datasets.DatasetsTab`, `Library.Tree` or `ActivityBar.Datasets`; see the convention in the [viewer tests README](https://github.com/philliphoff/EncDotNet.S100/blob/main/tests/EncDotNet.S100.Viewer.Tests/README.md)), `role` (`button`, `listItem`, `tabItem`, `treeItem`, `edit`, `checkBox`, `menuItem` and so on), `name`, `text` (a row's visible text, or an icon button's tooltip, when it has no name), `enabled`, `focused`, `patterns` (the actions it supports: `invoke`, `toggle`, `value`, `rangeValue`, `selectionItem`, `expandCollapse`) with their state (`toggle`, `value`, `selected`, `expanded`), and `bounds` in its window. `filter` `interactive` (default) keeps elements with an id or an action and lifts the children of the rest; `all` lists everything. `root` (an id or ref) lists one subtree. `depth` (0–25, default 25) and `maxNodes` (default 400) limit the size, and `truncated` says when either cut. An element where depth ran out above elements the listing would show has `more: true`: pass its `ref` as `root` to list the next levels. The map is one element; use the map tools for chart content. |
| `ui_invoke`, `ui_set_value`, `ui_toggle`, `ui_select`, `ui_expand`, `ui_collapse`, `ui_focus`, `ui_context_menu` | Yes | Act on one element as the user does: click a button or menu item (`ui_invoke`); replace a text box's text or set a slider (`ui_set_value`, `value`); flip a check box or toggle button, or set it with `state` `on` or `off` (`ui_toggle`); select a list row, tab, tree node or radio button (`ui_select`); expand or collapse a tree node, expander, combo box or submenu; move keyboard focus (`ui_focus`; leaving a text box runs its lost-focus behaviour, so an in-place rename commits); or open a context menu as a right-click does, selecting the row or node first (`ui_context_menu`). Target an element by `id` or `ref`, not both. An id repeated in every row (such as `Datasets.Row.Remove`) is ambiguous alone: scope it with `within` (the row's ref or an ancestor's id), or use the ref. Returns the element afterwards. Errors: `ui_element_not_found` (with similar ids on screen), `ui_element_ambiguous` (each match's `ref` and row text), `ui_element_disabled` and `ui_action_not_supported` (with the element's `patterns`). A closing dialog or popup animates briefly after the call returns, so read `ui_tree` again before relying on it being gone. |

## Check a route

`check_route` checks a route against the loaded data in one run, with the
same checks as SoundCharts' Check route and `s100 route check`:

- **chart**: land, drying ground and chart coverage in the loaded S-101 cells
  (and S-401, and translated S-57), and, with a safety contour and depth,
  depth areas, S-102 shoals, soundings and charted dangers.
- **areas**: S-101 regulated areas and S-122 protected areas.
- **warnings**: S-124 navigational warnings.
- **clearance**: the under-keel clearance, when every leg has a draft.
- **weather**: wind and significant wave height from loaded GRIB2 and NetCDF
  forecasts along the route at the ETAs, against the vessel's limits.

It returns the whole report: the verdict, whether each check ran, every
finding with the numbers behind it, and the clearance.
[Route checks and under-keel clearance](route-checks.md) lists every finding
code, its group and when it fires. The result isn't for navigation; show its
`disclaimer` once, with the findings.

Pass the route in one of two ways:

- **A polyline.** `polyline` is `{"vertices":[[lat,lon],...]}`, and each pair
  of consecutive vertices is a leg. Both hosts accept this form.
- **A route.** In SoundCharts, pass `routeId`, or neither `routeId` nor
  `polyline` for the active route. The values are the ones Check route
  uses: each leg's port and starboard cross-track limits (XTD), and the
  route's passage values with each leg's overrides (`get_passage`,
  `set_passage`, `set_leg_attributes`). `s100 mcp serve` has no routes and
  returns `invalid_argument` for this form.

The other arguments come in groups, each an object:

- `vessel`: the boat and its safety settings. The same object is meant for
  every tool that judges water against a boat.
- `window`: the departure sweep.
- `weather`: forecast limits and tropical cyclones.
- `limits`: distances and kinds that tune the chart and area checks.
- `samples`: clearance sampling, and whether the samples are returned.

For example:

```json
{
  "polyline": "{\"vertices\":[[48.40,-122.66],[48.41,-122.64]]}",
  "departure": "2026-11-20T15:00:00Z",
  "vessel": { "draftMeters": 2.0, "requiredUkcMeters": 0.5, "speedKnots": 6,
              "safetyContourMeters": 5, "safetyDepthMeters": 5 },
  "window": { "from": "2026-11-20T12:00:00Z", "to": "2026-11-20T20:00:00Z", "stepMinutes": 15 }
}
```

`vessel.safetyContourMeters` and `vessel.safetyDepthMeters` (together) add the
depth and danger checks, as SoundCharts' findings list runs them with the
mariner's settings. Without them no depth area, sounding, S-102 shoal or
charted danger is checked: the chart check is `partial` with the reason
`safety_settings_missing`, so check it before reading a `clear` verdict as
clear water. Each leg's dangers are also judged against that leg's draft +
squat + required UKC.

These `vessel` values override every leg's value:

- `draftMeters`. With a draft on every leg, the clearance check runs.
- `speedKnots`: the speed, over the ground unless `speedThroughWater` is
  true.
- `speedThroughWater`: the speeds are through the water. Every check's ETAs
  (water level, warnings, areas, weather and timing) then add the current
  along the track to each 500 m stretch: S-111 where it covers the place and
  time, else a current-station prediction within reach (with
  `--tide-predictions`). Where neither has a value at the ETA, the speed is
  taken as over the ground and the stretch is a `data.no_current_coverage`
  finding (info). The result's `currents` gives `applied`, the `sources`
  read (`origin` `s111` or `prediction`) and `withoutCurrentNm`; it's `null`
  with speeds over the ground. Set across the track isn't applied.
- `squatMeters`: a fixed allowance.
- `blockCoefficient`: estimates each leg's squat from its speed with
  Barrass's formula, `Cb × V² / 100` m (V in knots), instead of
  `squatMeters`, which stays for legs without a speed. `confinedWater` true
  doubles it for a confined channel. Each `clearance.legs[]` entry reports
  the `squatMeters` used and its `squatSource`: `fixed`,
  `estimated_open_water` or `estimated_confined`.
- `requiredUkcMeters`: when unset, the clearance check uses 0 m and sets
  `noMarginSet`.

`vessel.airDraftMeters` and `vessel.requiredAirGapMeters` replace the route's
own (SoundCharts' Passage card). Their sum is the S-101 2.1.0 Safety Height:
a bridge span whose charted vertical clearance is at or below it is a
`route_check.overhead_on_route` finding in `must_review`. Without an air draft
every span on the track is listed in `check`. See
[Bridge spans and air draft](route-checks.md#bridge-spans-and-air-draft).

`window` sweeps departures for the departure window: from `from` to `to`
every `stepMinutes` (default 5), or, as `{}`, across the S-104 range that
covers the route. It needs a draft.

`window.constraints` adds the **timing** check, which judges the planned
departure and every swept departure against passage timing constraints and
returns the result as `timing`. It needs a speed on every leg; without
`from` and `to` it sweeps the 24 hours from `departure`.

- `applyCurrents`: the speeds are through the water, as
  `vessel.speedThroughWater` says: the timing check's ETAs and running times,
  and every other check's ETAs, include the stream.
- `gates`: tidal gates, each at a `waypoint` (zero-based) or a `latitude`
  and `longitude` snapped to the track, with a `station` (a current station
  id or name, as `predict` (kind `current`) takes) or the nearest station that
  reaches the gate. Each gate has one or more of `slackWithinMinutes` (the
  ETA within that many minutes of slack water, which needs a station),
  `maxCurrentKnots` and `fairOnly` (the current with the track, or slack).
- `legLimits`: `[{leg?, maxOpposingKnots}]`, the strongest current against
  the track allowed on a leg, or on every leg without `leg`. A leg with no
  current data isn't judged.
- `arriveBy` and `arriveNotBefore`: the latest and earliest arrival.
- `arrivalTide`: `{minMeters?, maxMeters?}`, the water level at the arrival
  waypoint at the ETA (S-104, else tide predictions).

Currents come from loaded S-111 and, where it doesn't cover the place and
time, current-station predictions (`--tide-predictions`); without either,
`applyCurrents`, leg limits and current gates leave the check `partial`
with `currents_missing`. Gates that name a station read its prediction. A station reaches
2 km by water (`--current-station-reach`). Predictions are the astronomical
tidal current only: quote `timing.caveat` with the times.

`timing` has `planned` (the planned departure in full: arrival, running
time, each leg's running minutes with and without currents, its mean
current along the track and the strongest against it, each gate's ETA,
current and nearest slack, and each constraint with `code`, `holds`,
`detail`, `value` and `limit`), `departures` (each swept departure with its
running time and the codes of the constraints that fail), and `windows`:
each run of departures that meets every constraint, with its `best`
departure, nearest slack at the slack gates or else the shortest running
time. The constraint codes are `gate.slack`, `gate.max_current`,
`gate.fair`, `leg.opposing_current`, `arrival.by`, `arrival.not_before` and
`arrival.tide`.

`weather.maxWindKnots` or `weather.maxWaveHeightMeters` runs the weather
check. Each replaces the route's own limit (RTZ `vesselMaxWind` and
`vesselMaxWave`); SoundCharts' Check route uses the mariner's limits instead
(`get_route_weather_settings`). Without a limit from either, the weather check
is `skipped` with `weather_limits_missing`, and without a weather dataset with
`weather_missing`.

With an NHC tropical cyclone advisory loaded, the weather check also tests
the route against each storm within 600 NM, with or without limits, as
`weather.cyclones` says: `checkAgainstKnots` (34, 50 or 64; default 34),
`reportClosestApproach` (default true) and `mustReviewInside`
(`"64"`, `"50"`, `"34"` or `"never"`; default `"50"`). SoundCharts uses the
mariner's settings (`get_route_weather_settings`). See
[Tropical cyclones](route-checks.md#tropical-cyclones).

`limits` tunes the chart and area checks:

- `corridorHalfWidthMeters` overrides every leg's limits. It's a
  **half-width**: how far the corridor reaches to port, and to starboard, of
  the track, so the corridor is twice as wide. Any side without a limit uses
  50 m.
- `trackClearanceMeters`: how close to the track line an aid to navigation,
  structure or overhead feature counts as on the track (default 30 m).
- `nearbyDistanceMeters`: how far beyond the cross-track limits a danger or
  hazard counts as near the route (default 185.2 m, 0.1 NM).
- `berthRadiusMeters`: how far from the departure and arrival waypoints
  structures that raise the safety contour alert count as the berth (default
  100 m; 0 turns it off). They're one info `route_check.berth_structures`
  finding per end instead of crossings. Pontoons, piers and wharves within
  60 m of one already grouped join it, out to four times the radius, so a
  large marina's docks count as one berth.
- `areaKindsOff`: kinds of prohibited area and area with special conditions
  to turn off, by name (such as `anchorage_area` or `marine_farm`). Their
  areas aren't reported; one `route_check.area_kind_off` finding per kind
  says the route meets them.

`samples` sets the clearance sampling: `spacingMeters` (default 50; each
sample keeps the shoalest depth of its stretch), `include` to return the
per-leg results and samples, and `max` (default 500; extra samples are
thinned, keeping the tightest of each run).

An invalid value is `invalid_argument` with its path as the parameter, such
as `vessel.draftMeters`.

SoundCharts and `s100 mcp serve` take the same arguments: the tool's schema
is built from the request the check runs on.

The legs' speeds give ETAs from `departure` (default: the route's departure,
or SoundCharts' view time when it has none; for a polyline, now). Areas,
warnings and water levels are judged at the ETAs, and where a leg has no
speed, at the departure. So is the weather.

The result has:

- `verdict`: the one answer, worst first. Its `kind` is `must_review` (a
  Must review finding, or the clearance is below your UKC setting),
  `water_level_ends_before_arrival`, `check` (Check findings, or a tight or
  incomplete clearance) or `clear`. `title` says it in the app's words, and
  `headlineId` is the finding that names it.
- `checks`: each check's `name` (`chart`, `areas`, `warnings`, `clearance`,
  `weather`),
  its `state` (`ran`, `partial` or `skipped`), the `reason` when it didn't
  run in full (such as `safety_settings_missing` or `draft_missing`) and its
  `findingCount`.
- `findings`, sorted by group and then by distance. Each has an `id`, `code`,
  `group`, `category` (`chart`, `depth`, `area`, `warning`, `clearance`,
  `confidence`, `data` or `weather`), `title`, `meta`, `legIndex`, `distanceNm`, a
  `location` and the `feature` behind it. Its `details` carry the numbers,
  so clients needn't parse the text: a danger's depth, side, offset and the
  threshold that fired, a shoal's least depth and threshold, an area's
  restrictions, categories, dates and whether it's in force, a clearance
  stretch's minimum, margin and minutes below, and a weather stretch's
  quantity, state, time window, limit and highest value. An S-124 finding has its
  `warning` instead: its number, title, locality, `relation`, `status`,
  `from`, `until`, `atEta`, validity, cancellation date and text.
- `summary`: the counts per group and its `text` ("2 to review", "1 to
  check" or "No findings for your settings").
- `legs`: each leg's corridor, with `portMeters` and `starboardMeters`.
- `clearance`: the under-keel clearance (below), or null when the clearance
  check didn't run.
- `weather`: the weather check, or null when it didn't run: its `verdict`
  (`inside_cyclone_radius`, `above_limits`, `forecast_ends_before_arrival`,
  `incomplete` or `within_limits`), the `limits` it used with their `origin` (`settings` or
  `route`), `maxWind` and `maxWaveHeight` with where and when, `sampleCount`
  and `notCheckedCount`, the `datasets` it read, and with `window` the
  departure sweep across the forecast (`window`), each departure with the
  `cycloneRadiusKnots` it meets and its `cycloneClosestNm`. With a storm near
  the route, `cyclones` lists each one's `strongestRadiusKnots`, `inCone`,
  `beyondForecast` and `closestApproach` (distance, ETA, the storm's centre
  and whether it's a forecast point, an estimate or the best track), and
  `cycloneSettings` gives the settings used. Grid weather findings are always
  `check`; a storm's radii follow `cycloneMustReviewInside` and its closest
  approach is `info`. See
  [Weather along the route](route-checks.md#weather-along-the-route).
- `datasets`: the datasets behind the result, and the `disclaimer`.

In SoundCharts, `get_findings` shows the same findings in the route's list.

### Under-keel clearance

The clearance check computes, at each sample's ETA, UKC = charted depth +
water level − draft − squat, and compares it with the required UKC. It uses
the same engine as SoundCharts' Check route (the `EncDotNet.S100.Navigation`
package). Stretches below your UKC setting, of lower confidence or without
data are also findings (`clearance.*`, `confidence.*` and `data.*` codes).

How it samples and classifies:

- **Charted depth** comes from S-102. Where there's no S-102, or a cell is
  NoData, it falls back to S-101: the shallowest covering `DredgedArea`, then
  `DepthArea` (DRVAL1), then a `Sounding` within 250 m. S-401 cells and
  translated S-57 cells are read the same way, and the `disclaimer` names each
  by its own product. These depths are lower confidence
  (`charted_depth_from_s101`).
- **Spacing.** Along S-102, the check steps at half the finest grid cell so no
  cell is skipped. Each sample stands for at most `samples.spacingMeters`
  (default 50) and keeps the shallowest depth in its stretch.
- **Water level** comes from S-104 at the ETA, interpolated between time
  steps. Grids are used first, then the nearest station within 10 km
  measured through the loaded charts' water. Where the host has turned tide
  predictions on, a harmonic prediction at the tide station nearest by water
  fills in where no S-104 covers; its `waterLevels` entry has `kind:
  "prediction"`, the station, its name, any reference station and the caveat
  "Astronomical tide only, not a forecast." Outside the S-104 extent or time
  range, with no prediction in reach, or where a value is NoData, the sample
  is `no_data` ("water level not applied").
- **Datums.** When the S-102 or S-101 and S-104 vertical datums differ, the
  water level is reported but not applied, and the stretch is a
  `datum_mismatch` gap. When a datum isn't declared, or isn't an S-100 code,
  the water level is applied and the stretch is lower confidence
  (`datum_unconfirmed`).
- **States:**
  - `meets_settings`
  - `tight`: less than 0,5 m above the required UKC.
  - `below_setting`
  - `no_data`
- **Confidence** is reported separately from the state, as a list of
  reasons: `charted_depth_from_s101`, `datum_unconfirmed` and
  `water_level_predicted`, or an empty
  list at full confidence. A swept departure can also carry
  `water_level_from_lowest_low`: no water level covers part of the route,
  and the charted depth meets the setting there at the lowest water level
  applied on the route during that departure's passage, capped at 0 m.
  `water_level_at_chart_datum` is the same with no water level applied
  during the passage, so the gap was judged at 0 m. A sample on S-101 depth that meets the required
  UKC is `meets_settings` with `confidence: ["charted_depth_from_s101"]`.
  SoundCharts draws it in the band's colour, dashed. The result, `minimum`,
  each leg, each sample and each swept departure has a `confidence` list.
- **Verdict**, in priority order:
  1. `water_level_ends_before_arrival`
  2. `below_setting`
  3. `incomplete_data`
  4. `meets_settings_tight`
  5. `meets_settings`

  `verdictTitle` gives the same verdict in the app's words, such as "Below
  your UKC setting in 2 places".

`clearance` has:

- `departure` and `arrival`.
- `verdict` and `verdictTitle`, as above.
- `minimum`: the smallest margin over the required UKC, with where and when.
- `minutesBelow` and `placesBelow`.
- `confidence`: the lower-confidence reasons anywhere on the passage. The
  verdict follows the clearance band; confidence qualifies it.
- `gaps` and `lowConfidence`: stretches by kind, with their distances and
  times.
- `sources`: the S-102 and S-101 datasets, the S-104 datasets and stations,
  the datums and the largest S-102 uncertainty.

Set `samples.include` to add `legs` and `samples`. Each leg has the values
used, the minimum, the `worstState`, the minutes below the setting,
`lowConfidence`, its `confidence` reasons and `noWaterLevel`. Each sample has
its depth source, dataset and cell, uncertainty, water level, station, time
step and datum agreement. `samples.max` (default 500) caps the list, and the
samples with the least clearance are kept.

To find a departure window, pass `window`. It sweeps the whole S-104
time range that covers the passage, as SoundCharts' departure band does, or
from `window.from` to `window.to` when you give them (`window.stepMinutes`,
default 5, between departures). The S-104 sweep starts at the first whole
step after the data starts and ends where it ends; over a long forecast the
step widens to stay under 2000 departures. The result's `window` lists every
departure's verdict and confidence, the runs of departures that meet your
settings, the meeting departure nearest `departure`, `windowConfidence`, and
`arrivalAfterDataEnds`: the departures that arrive after the S-104 data ends,
which never meet your settings. A departure that meets your settings with
lower confidence still counts as meeting them; `windowConfidence` lists the
reasons among the meeting departures, as the caveat on the window.

## Sample a cross section

`sample_cross_section` answers "how wide is the deep part, and when?" along a
straight line, such as one across a channel. It reads charted depth and water
level as `sample` and `check_route` do, so all three agree for the same point
and time. It only reads: to show a section in SoundCharts, use
`set_cross_section`, which works out the same widths at its map's view time.

Pass these arguments:

- `a` and `b`: the ends of the line, each `{"latitude": …, "longitude": …}` or
  `[lat, lon]`. Widths are measured along the line, so draw it square to the
  channel.
- The needed depth: either `neededDepthMeters`, or `draftMeters` with optional
  `squatMeters` and `requiredUkcMeters` (default 0), which are added.
- `time`: the time of the water level. Without it, SoundCharts uses its map's
  view time, and with the map split `map` names the map. `s100 mcp serve` uses
  the first water-level step on the line, or now when no dataset has one.
  `timeBasis` says which was used: `requested`, `map`, `first_step` or `now`.
- `times`: a `range` (a width every 30 minutes) or a `series` (every
  `stepSeconds`) adds `widths` beside the section at `time`, at most 500. An
  `instant` stands in for `time`.
- `outOfRange`: what to do when `time` is outside the water-level data.
  `error` (default) returns `time_out_of_range`; `nearest` uses the nearest
  time with data, and sets `timeStatus`. Unlike `sample`, there's no tolerance
  of one step past the ends, as in `check_route`.
- `maxSamples`: the most samples to return (default 50; `0` for none).

```json
{
  "a": [47.6, -122.42],
  "b": [47.601, -122.415],
  "draftMeters": 9.5,
  "requiredUkcMeters": 1.5,
  "time": "2026-12-17T08:00:00Z",
  "times": "{\"kind\":\"series\",\"from\":\"2026-12-17T00:00:00Z\",\"to\":\"2026-12-18T00:00:00Z\",\"stepSeconds\":600}"
}
```

The result has:

- `navigableWidthMeters`: the longest single stretch where charted depth plus
  water level is at least `neededDepthMeters`, rounded down to a whole metre.
  Stretches are never added. `isAtLeast` is `true` when the real width may be
  more. `navigableWidthLessUncertaintyMeters` takes off the S-102 uncertainty.
  When the width is 0, `shortfallMeters` says how much water is missing.
- `stretches`: each with `startMeters` and `endMeters` from A, `widthMeters`,
  `shallowestDepthMeters`, and what ends it (`startLimit` and `endLimit`:
  `too_shallow`, `danger`, `gap` or `line_end`).
- `gaps`: the parts that aren't counted, with a `reason`: `no_charted_depth`,
  `sounding_only`, `outside_water_level_time` or `danger`.
- `dangers`: charted wrecks, obstructions and rocks within 50 m of the line,
  each with its `judgement`: `deep_enough`, `too_shallow` or `unknown_depth`.
  The last two end the stretch they stand in.
- `samples`: the distance from A, charted depth and kind, water level and its
  status, and the sum. Thinning keeps the two ends and the shallowest sample of
  each run between them. `sampleSpacingMeters` is the spacing the widths use,
  and `returnedEveryMeters` the length each returned sample stands for.
  `isSpacingLimited` is `true` when the line is too long for the data's own
  spacing (2,000 samples).
- `depthSources` and `waterLevelSources`, with their vertical datums. A tide
  prediction's `source` has the caveat to quote.
- `confidence`: `charted_depth_from_s101`, `datum_unconfirmed` and
  `water_level_predicted`, as `check_route` gives them.
- `waterLevelReasons`: why no water level is applied at some samples. With
  `datum_mismatch`, `no_coverage` or `no_data`, the depth there is at chart
  datum, for the same needed depth.

`stretches`, `gaps` and `dangers` list at most 100 entries each;
`stretchCount`, `gapCount` and `dangerCount` give the totals. In `widths`, a
`navigableWidthMeters` left out means that the time is outside the water-level
data. When none of the window has data, the call returns `time_out_of_range`.

The result isn't for navigation.

## Navigability over an area

`get_navigability_grid` answers "where can this boat go?" for a whole area at
once, for planning a route or explaining one. Give the box (`south`, `west`,
`north`, `east`), a `cellMeters` (default 50 m), and `draftMeters`,
`safetyContourMeters` or both. Each cell is one of:

- **navigable**: charted water at least the larger of the draft and the
  safety contour deep, with no danger in it.
- **shoal**: charted water shallower than that, drying ground included.
- **hazard**: charted water with a wreck, obstruction or rock in the cell at
  or shallower than `hazardDepthMeters` (default the minimum depth), or of
  unknown depth; or with a structure standing in the water that `check_route`
  flags when a track cuts or passes it: one that raises the SafetyContour
  alert, such as a breakwater, pier, pontoon or hulk, or a pile, platform or
  other structure (not an aid to navigation); or, when `safetyHeightMeters`
  is set, an overhead bridge span whose charted vertical clearance is at or
  below it. `includeHazards: false` leaves dangers, structures and overhead
  clearances out.
- **land**, **uncharted** (no loaded chart covers it), or **no_depth**
  (charted water without a charted depth).

A cell's class comes from the finest chart cell at its centre, as the route
check's water mask does. Its depth is the least charted depth at its centre and
four corners: S-102 where a surface has a value, otherwise the finest S-101
or S-57 cell's dredged or depth area. Depths are charted, with no water
level, and aren't reduced to a common vertical datum.

The reply is a summary, not the grid:

- `grid`: the edges, `rows`, `columns`, `cellMeters` and the degrees per row
  and column. Row 0 is the southernmost row and column 0 the westernmost.
- `counts` per class and `navigableAreaKm2`.
- `shoalestNavigable`: the navigable cell with the least depth, with the kind
  and dataset of its centre's depth.
- `largestNavigableArea`: its cells and area, how many separate navigable
  areas there are, and its most open cell. Cells join through their sides.
- `connection`, with `connect: [[lat,lon],[lat,lon]]`: whether a navigable way
  joins the two positions. If not, `reason` says why (`from_not_navigable`,
  `to_not_navigable`, `no_navigable_way`, or off the grid). If so,
  `narrowest` is where the widest way between them is narrowest, with its
  `clearanceMeters` to the nearest cell that isn't navigable. A position at a
  berth is often in a shoal or land cell, so test from the water outside it.
- `datasets`: the chart and S-102 datasets overlapping the box.
- `file`: the grid, written on the server under the system's temporary
  directory, with its `path`, resource `uri` (`s100://grids/{id}`), `bytes`
  and `layout`. `format: "npy"` (the default) is a
  NumPy structured array with fields `depth_dm` (int16, decimetres, −32768
  for none) and `class` (uint8: 0 uncharted, 1 land, 2 navigable, 3 shoal,
  4 hazard, 5 no_depth); `numpy.load(path)` reads it. `"raw"` is the int16
  depths then the class bytes, both row-major from the south-west. `"none"`
  writes nothing.

The path is on the server's machine, so a client on another machine (the HTTP
transport) can't open it. The reply also carries a `resource_link` content
block to the same file: such a client fetches the grid with
`resources/read` on its `uri`, and gets the file's bytes as a blob. Grids are
kept for 24 hours, up to the 50 newest; an expired one returns
`ResourceNotFound`, so call the tool again. `includeImage: true` adds a PNG of the grid, north
up, at most 1024 pixels a side: tan land, grey uncharted, pale blue shoal,
blue navigable water (darker deeper) and red hazards.

A grid has at most 6,000,000 cells. A bigger one returns `grid_too_large` with
`suggestedCellMeters`, a cell size that fits the box. A 25 m grid of the San
Juan Islands (about 4.9 million cells over 45 NOAA cells) takes about a
second once the cells are loaded.

## Plan a route

`plan_route` suggests a route through a list of stops: `from`, `to`, and
`via` in between for a whole itinerary in one call. Points are
`{"latitude":…,"longitude":…}` or `[lat, lon]`. It plans on the same grid as
`get_navigability_grid`, so a plan, the grid and `check_route` read the
charts the same way.

- **Depths, clearances and water level.** `vessel` is the object `check_route`
  takes. Between the stops the route keeps to water at least the larger of
  draft + squat + required UKC and the safety contour deep, with no danger or
  structure in the cell. Within `limits.berthRadiusMeters` (default 300 m) of a
  stop it may use water down to draft + squat and blocked regulated areas are
  downgraded to a penalty, so it can reach a berth or anchorage. When
  `vessel.airDraftMeters` is set, bridge spans whose charted vertical
  clearance is at or below `airDraftMeters` + `requiredAirGapMeters` (default
  0) block their cells too, matching `check_route`'s `must_review` rule for
  overhead clearances. Give a draft, a safety contour or both. By default
  (`useWaterLevel: false`) planning uses static charted depths. Set
  `useWaterLevel: true` to adjust charted depths by loaded S-104 or
  tide-prediction water levels: when `vessel.speedKnots` is set, the planner
  applies the lowest water level over the estimated passage window from
  `departure` (`basis: "lowest_over_period"`, S-98 Appendix D-2.5); without a
  speed, it applies the water level at `departure` (`basis: "at_time"`).
  Cells with missing coverage, `NoData`, or a mismatched vertical datum fall
  back conservatively to static chart datum, and charted dangers and
  structures always remain judged at static chart datum (matching
  `check_route`).
- **Stops.** A stop on land, in water too shallow, or on a structure moves to
  the nearest navigable water within `limits.snapRadiusMeters` (default
  5 km), as `sample`'s `nearestNavigable` finds it. `stops` gives where each
  stop was asked for, where the route uses it, and for one that `moved`, the
  `reason`, `movedMeters` and `bearingDegrees`.
- **Areas and warnings.** Away from the stops, in-force S-101 entry-prohibited
  areas (`restriction` 7), areas to be avoided (`restriction` 14) and traffic
  separation zones are hard-blocked (respecting polygon holes and S-101
  finest-cell precedence) unless their kind is turned off in
  `limits.areaKindsOff` (the same S-101 `ProhAre` kind names `check_route`
  takes, and forwarded to the trailing check). Active S-124 navigational
  warning surfaces and curves are heavily penalised by default so routes
  detour around them wherever a navigable way exists without stranding a stop
  inside a broad harbour or NAVAREA advisory. `avoid` sets which soft kinds
  to steer around: `warnings`, `caution_areas`, `restricted_areas`,
  `anchorages` and `protected_areas` (S-122); it defaults to `["warnings"]`
  (pass `[]` to turn warning avoidance off). Date ranges, seasons and S-124
  validity and cancellations are judged at `departure` (default now).
- **Caller avoid zones.** `avoidZones` lets callers add their own exclusion
  polygons (`vertices`: at least 3 positions as `[lat, lon]` or
  `{"latitude":…,"longitude":…}`) or circles (`center` and `radiusMeters`) in
  a single call, each with `mode: "hard"` (default: impassable away from the
  stops, downgraded to a penalty within `limits.berthRadiusMeters` so stops
  stay reachable) or `mode: "soft"` (high penalty: detoured around whenever a
  navigable way exists).
- **The way.** A least-cost search through the grid: each step costs its
  length, more within `limits.comfortMeters` (default 200 m) of anything
  that isn't navigable, so the route keeps to open water where there's room.
  `clearanceMeters` sets a hard minimum room away from the stops (default
  0). `prefer` (`fairways`, `dredged_areas`, `recommended_tracks`) makes
  charted Fairway, DredgedArea and RecommendedTrack water cheaper, as a
  dredged channel needs. Charted directed traffic lanes (S-101
  `TrafficSeparationSchemeLanePart` and `RecommendedTrafficLanePart` with
  `orientationValue`, and translated S-57 `TSSLPT`/`RCTLPT` with `ORIENT`)
  are respected automatically: the route follows traffic flow rather than
  running against a lane, and crosses lanes near-perpendicularly (COLREGs
  Rule 10). Round each stop the grid has 5 m cells, for marina
  entrances; in between, 20 m cells (coarser on a long leg), and 5 m again
  where a channel is too narrow for those.
- **Waypoints.** The way is cut to the turns a straight line can't skip. A
  shortcut stays in navigable cells, respects directed lane flow, keeps the
  room of the stretch it replaces (up to half the comfort distance), and does
  not cut into blocked or higher-penalty areas or warnings. After
  simplification, each leg is checked against the vector chart and regulated
  areas: if a coarse cell or shortcut still clips a sub-cell rock, land spit,
  structure or prohibited area farther than `limits.berthRadiusMeters` from the
  stops, only the affected sub-segment is locally re-routed on a 5 m patch grid
  with an exclusion buffer around the finding (capped at two passes per leg,
  keeping only improvements).

The result has `distanceNm`, the `legs` (each with its stops, `distanceNm`,
`runningMinutes` at `vessel.speedKnots` with no current, the range of its
waypoints, and its least depth and clearance away from the stops),
`waypoints` in the shape `append_waypoint` takes (stops named `from`,
`via 1`, … `to`), `polyline`, the route as `check_route`'s `polyline`
argument, and when `useWaterLevel: true` applied water-level data,
`waterLevel` (`basis`, `from`, `to`, and `sources`). With `check` (default
true) it runs `check_route` with the same vessel, `departure` and
`limits.areaKindsOff`, and adds a summary: the `verdict`, counts by group,
`mustReviewAwayFromStops` (must-review findings farther than the berth radius
from every stop: the ones the plan answers for), the five worst findings and
any check that didn't fully run. Run `check_route` on `polyline` for the full
report.

- **Alternatives.** Pass `alternatives` (`1`–`3`, default `1`) to return
  topologically distinct alternate corridors alongside the primary route
  (for example, opposite sides of an island). Top-level fields always
  describe the primary route; when `alternatives > 1` and distinct passages
  exist, `alternatives` lists each ranked candidate (`rank`: `2`, `3`) with
  its `distanceNm`, `deltaDistanceNm` relative to the primary, `legs`,
  `waypoints`, `polyline`, and (when `check` is true) its `check` summary
  against the same vessel, `departure`, `weather` and `window`. When `alternatives` is `1`
  or no distinct passage exists within the detour cap, `alternatives` is
  omitted.
- **Departure window.** Pass `window` (the same `{from, to, stepMinutes, constraints}`
  object `check_route` takes; `{}` sweeps the S-104 water-level range over the
  route; requires `check: true`) to run an integrated departure sweep on the
  primary route and every alternative in one call. When at least one sweep
  (clearance, timing or weather) produces window data, `check.window` (and each
  `alternatives[].check.window`) reports a compact `PlanRouteWindowSummary`:
  `from`, `to`, `stepMinutes`, `clearanceWindows`, `nearestClearDeparture`,
  `clearanceConfidence`, `timingWindows`, `currentsApplied`,
  `plannedRunningMinutes`, `weatherWindows`, `combinedWindows` (exact
  time-range intersection of every sweep that ran), and `bestDeparture`
  (preferring the fastest `timingWindows[].best` inside `combinedWindows`,
  else `nearestClearDeparture` inside `combinedWindows`, else the start of the
  combined window closest to `departure` or the earliest combined window).
  Omitted when `window` is not supplied or no sweep produced window data.
- **Weather and tropical cyclones.** Pass `weather` (the same
  `maxWindKnots`, `maxWaveHeightMeters` and `cyclones` object `check_route`
  takes) to steer around loaded GRIB2/NetCDF wind and wave exceedances and
  NHC tropical cyclone advisories during planning and include weather in the
  trailing `check` summary (and `check.window.weatherWindows` when `window`
  is set). Forecast wind/wave exceedances, cyclone cones and weaker tested
  cyclone wind radii carry soft routing penalties so the route detours around
  them where water exists; must-review cyclone wind radii
  (`mustReviewInside`, default 50 kt) are hard-blocked away from the stops
  (downgraded to a high penalty inside the berth radius). With
  `vessel.speedKnots`, weather and cyclones are judged over the estimated
  passage window from `departure`; without a speed, at `departure` alone.

In SoundCharts, `routeName` creates the primary route, makes it active and
returns its `routeId`. Elsewhere it returns `invalid_argument`.

When there's no route it returns `no_route_planned` with `reason`
`stop_not_navigable` (and `stopIndex`) or `no_navigable_way` (and `legIndex`,
plus a structured `blockage` object naming `kind` — `land_barrier`,
`shoal_bar`, `uncharted_gap`, `hazard_or_structure`, `bridge_clearance`,
`prohibited_area`, `avoid_zone`, `weather_or_cyclone`, `clearance_too_wide`, or `mixed` — its
`location`, `closestFrom` and `closestTo` reachable positions, and
`controllingDepthMeters` for a shoal bar or `gapExtent` for an uncharted gap).
Routing itself doesn't optimise around tidal gates or currents (even when
`useWaterLevel: true` adjusts depths for a static snapshot or window
minimum): pass `window.constraints` to evaluate tidal gates, opposing-current
limits and arrival constraints across the planned primary and alternative
corridors, or run `check_route` on `polyline` for the full per-departure table.

On the 45 NOAA cells of the San Juan Islands, planning the seven-day loop
from Cap Sante (1.1 m draft, 1.5 m safety contour) as one itinerary takes
about 50 seconds, within about 10 % of hand-checked routes' distances, with
no must-review finding away from the stops.

## Repair a route

`repair_route` surgically repairs an existing route — either a `polyline`
(`{"vertices":[[lat,lon],...]}`) or a SoundCharts host route (`routeId`, or
omitted with no `polyline` for the active route) — without replanning clean
legs.

- **Targets.** Away from the route's overall departure and arrival
  (`limits.berthRadiusMeters`, default 300 m — intermediate waypoints are not
  treated as berth ends), it checks the route against charts (land, shoals,
  dangers, structures, and low bridges with `vessel.airDraftMeters`), in-force
  S-101 entry-prohibited areas / areas to be avoided / traffic separation zones
  (unless turned off in `limits.areaKindsOff`), active S-124 navigational
  warning crossings (on by default via `avoid: ["warnings"]`), and any
  caller-supplied `avoidZones` (polygons or circles, mode `"hard"` or
  `"soft"`).
- **Surgical patching.** Clean legs keep their exact original waypoints and
  build zero grids. Only stretches with findings or `avoidZones` intersections
  (including stretches bridging across an offending intermediate waypoint) are
  locally detoured on a fine 5 m patch grid (or `limits.cellMeters`) and
  spliced back, respecting `clearanceMeters`, `prefer`, `avoid`, `avoidZones`,
  directed traffic lanes and optional `useWaterLevel: true`.
- **Host defaults and persistence.** When repairing a SoundCharts host route,
  any omitted `vessel` draft, squat, required UKC, speed, air draft or air gap
  falls back to the host route's values, and `departure` defaults to the route's
  departure. Pass `routeName` in SoundCharts to create a new active route from
  the repaired waypoints and return its `routeId`.
- **Result.** Returns `changed`, `distanceNm`, `deltaDistanceNm`,
  `initialFindingCount`, `remainingFindingCount`, `minimumDepthMeters`,
  `berthDepthMeters`, per-leg `legs` (`index`, `distanceNm`, `runningMinutes`,
  `firstWaypoint`, `lastWaypoint`, `changed`, `initialFindings`,
  `remainingFindings`), `waypoints`, `polyline`, optional `waterLevel`, and
  with `check` (default `true`) a short `check_route` summary. Not for
  navigation.

## Times outside the data

`sample` doesn't return a water level, current or weather value for a time
the data doesn't cover unless you ask for one. This matches the Timeline, which
shows that there's no data at that time instead of a stale frame.

- **Dataset selection depends on time.** Of the S-104 and S-111 datasets that
  cover the point, those whose time range contains the requested time are used.
  The finest grid wins among them, then the newest run (by `issueDate` and
  `issueTime`). With two runs or two models loaded at one point, the one that
  covers the time is sampled even if the other is finer. For station series,
  runs that report the same station are chosen between the same way.
- **Tolerance.** A time within one time-step interval of either end of a
  dataset's range counts as in range and samples the nearest step. With hourly
  steps ending at 21:00Z, 21:20Z samples 21:00Z.
- **A single instant is strict by default.** For `time`, or `times` with
  `kind: "instant"`, a time outside every covering dataset's range returns
  `time_out_of_range`. Its `details` give `requestedTime`, `datasetId`,
  `validFrom`, `validTo`, `run` (when the dataset declares an issue time),
  `nearestStep` and `candidates` (every covering dataset with its range). Ask
  again at `nearestStep`, or tell the user the forecast doesn't reach that far.
- **Opt in to the nearest step** with `outOfRange: "nearest"`. The result then
  has `timeStatus: "before_start"` or `"after_end"`, and `value.sampleTime` is
  the step used. In-range results always have `timeStatus: "in_range"`.
  `outOfRange` defaults to `"error"`.
- **Ranges and series return the covered part.** When the window reaches past
  the data, the result has `truncated: true`, and `coveredFrom` and `coveredTo`
  give the part the data spans. Series instants beyond the data are dropped
  instead of all snapping to the last step. `time_out_of_range` is returned only
  when the window doesn't overlap the data at all. `outOfRange` doesn't affect
  windows.

## Images

`render_to_image` returns a result whose `Content` array holds, in order:

1. an `ImageContentBlock` with the base64-encoded PNG and
   `mimeType: "image/png"`, which MCP clients show inline;
2. a `TextContentBlock` with JSON metadata: `width`, `height`, `pixelDensity`,
   `imageFormat`, `byteLength`, and optionally `viewportWidth`,
   `viewportHeight` and `notes`.

`capture_app_screenshot` returns the same two blocks for the whole app window.

In SoundCharts:

- When you omit both `width` and `height`, the capture is sized to the
  on-screen map, so the PNG matches the user's view pixel for pixel. Otherwise
  the default is 1024 × 768, which letterboxes the map when its shape differs.
  If you pass only one dimension, the other keeps the default.
- `viewportWidth` and `viewportHeight` report the on-screen map size on every
  capture once the map is laid out. Use them to request a matching aspect
  ratio, or pass them to `pick_features` as `imageWidth` and `imageHeight`.
- The capture is taken from a copy of the map that shares its layers but has
  its own view, so it doesn't disturb the user's view or redraw the screen. The
  view, palette, time step and loaded datasets match what the user sees.

In `s100 mcp serve`, the image is a headless composite of the session's
datasets. It fits all of them unless `set_viewport` has set a view. `width` and
`height` are device-independent pixels, as in SoundCharts: with a
`pixelDensity` of 2 the PNG is twice as wide and tall, and its symbols, text
and lines are twice as many pixels across.

## Differences between the hosts

Most tools run the same code in both hosts. These differ:

### set_viewport

SoundCharts moves the live map. Pass exactly one of:

- a bounding box: `south`, `west`, `north`, `east`;
- a centre and Web Mercator zoom: `centerLatitude`, `centerLongitude`, `zoom`;
- a centre and scale: `centerLatitude`, `centerLongitude`, `scaleDenominator`
  (for example `50000` for 1:50,000).

`centerLat` and `centerLon` are accepted as older names for the centre.
With the map split, `map` (an id from `list_maps`) names the map to move;
without it, the active map moves. The result reports the moved map's id as
`map` and, in `linkedMaps`, the other maps that moved with it while the panes
are linked (`set_map_link`); `linkedMaps` is empty when they aren't.

Mixing forms, including `zoom` with `scaleDenominator`, is rejected.
`scaleDenominator` is converted at the centre latitude with the same 0.28 mm
pixel the status bar uses, so the status bar reads it back. `rotation`
(degrees clockwise, `0` is north-up, any finite value, normalised to
`[0, 360)`) turns the map on top of the frame. It must come with a frame form;
to rotate in place, repeat the same centre form with the new `rotation`.

The result echoes the applied rotation and `scaleDenominator`, read back from
the map after the change, so it reflects the zoom limits: 1:1,000 at the view's
latitude, and a zoom-out limit of 1:500,000,000 at the equator, which reads as
1:500,000,000 × cos(latitude) elsewhere. For a bounding box it also reflects the
fit to the map; it's omitted for a bounding box before the map is laid out.

SoundCharts draws the basemap and chart data one world copy either side of the
standard world, so longitudes from -540 to 540 are accepted and frame the
matching copy:

- A dataset kept in a continuous frame across the antimeridian, such as the NWS
  Alaska S-411 (bounds 175 to 225 from `open_dataset`), is framed at its own
  longitudes. For the Beaufort Sea, use
  `{south: 69.5, west: 190, north: 74.5, east: 220}` or
  `{centerLat: 72, centerLon: 205, scaleDenominator: 10000000}`. The same place
  in the standard world (`west: -170, east: -140`) shows the same data.
- A box with `west` greater than `east` crosses the antimeridian: its east edge
  is taken one world east, so `west: 170, east: -140` frames 170 to 220. A box
  can be at most one world wide.
- The result reports the framed box in that continuous frame (`west < east`,
  past ±180° where it was framed) and the map centre as `centerLat` and
  `centerLon`. The map keeps its centre within the loaded data and the
  basemap's world, so a far copy with nothing loaded may be pulled back; the
  echoed centre says where the map settled.

`s100 mcp serve` sets the view for later `render_to_image` calls. Pass either a
centre and scale (`centerLongitude`, `centerLatitude`, `scaleDenominator`) or a
bounding box (`minLongitude`, `minLatitude`, `maxLongitude`, `maxLatitude`).
`rotationDegrees` rotates the centre-and-scale form clockwise about the image
centre, and labels stay upright. Longitudes stay within -180 to 180, and the
box's west edge must be less than its east edge. Latitudes must be within the
Web Mercator limit (±85.05112878°). The result returns the applied view and the
previous one.

### Tools only SoundCharts has

`pick_features`, `capture_app_screenshot`, the own-ship tools, `get_depth_basis`, `get_legend`, the chart reference tools, the split map tools, the panel, Timeline,
dataset-state, display combination, notification, log, navigational warning, Library, SECOM and route tools, and the render
statistics tools need the app's UI, so `s100 mcp serve` doesn't provide them.
The shore-watch area, encounter, report, anchor and tag tools in [watch tools](#watch-tools)
need the shore watch's areas and monitors, which `s100 mcp serve` doesn't run
(the three chart compliance tools — `get_compliance_violations`,
`list_compliance_zones` and `set_compliance_rules` — are served by both hosts),
and the [sonar tools](#sonar-tools) need SoundCharts' live sonar.

## Example prompts

- "List the datasets loaded in the viewer and their bounding boxes."
- "What is the depth at 47.6062°N, 122.3321°W in the loaded S-102 dataset?"
- "Describe feature `LIGHTS.123` in the loaded S-201 dataset."
- "When is the tide above 2 m at Seattle tomorrow afternoon?" See
  [Find when the tide is above a height](scenarios/tide-above-a-height.md).
- "When is slack water at Deception Pass tomorrow afternoon?" See
  [Find slack water in a pass](scenarios/slack-water-in-a-pass.md).
- "Plan a mid-channel route from the harbour entrance to the marina: create a
  route, then add waypoints that stay clear of the charted safety contour, and
  set each leg's safety contour and cross-track limits."

## Security

- SoundCharts listens on `127.0.0.1` by default, so other computers can't
  reach it. `--mcp-bind` can change the address; keep it on loopback unless you
  control the network.
- There's no authentication. Any process on your computer can connect,
  including malicious code. Turn on the server only when you trust everything
  running locally.
- Many tools change SoundCharts' state, such as loading or unloading datasets
  or moving the view, palette or time. The **Changes state** column in
  [MCP tools](#mcp-tools) lists them. None can write arbitrary files.
- The `ui_*` tools can do anything a user can do, so they're registered only
  with `--mcp-test-hooks`, which is never saved.
- `s100 mcp serve` has no network listener by default. Only the process that
  starts it can talk to it. With `--transport http` it listens on loopback
  unless you pass `--host`, requires a bearer token on any other address,
  refuses requests from web pages on other origins, and leaves out the tools
  that open files by path or change the Library unless you pass
  `--allow-changes`. See [MCP over HTTP](cli.md#mcp-over-http).
