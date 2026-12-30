# Route providers and route map visibility

Status: implemented. Mockups in [route-providers-mock.html](route-providers-mock.html).

Builds on [Add-ins](../addins.md), [Add-in protocol](../addin-protocol.md),
[AIS tracking and add-ins](ais-tracking-and-addins.md), and
[Route check architecture](route-check-architecture.md).

## Why now

SoundCharts lets out-of-process add-ins supply AIS traffic (`ais.provider.v1`),
own-ship position (`position.provider.v1`), live sonar (`sonar.provider.v1`),
proactive alerts (`alerts.provider.v1`), and managed fleets (`fleet.provider.v1`).
Fleet operators and shore-side dispatchers also maintain curated libraries of
standard passages—ferry corridors, tug approaches, seasonal routes, and
contingency tracks—that vessels run repeatedly.

Today, getting those routes into SoundCharts means manually exporting and
importing RTZ or S-421 files on each workstation. Meanwhile, the Routes panel
draws every open route on the chart at once, which works for three or four
hand-drawn routes but breaks down once an operator has dozens of standard fleet
passages available.

This note designs two related changes:

1. **Active + Pinned map visibility** for all routes in the Routes panel, so
   holding dozens of routes doesn't clutter the chart.
2. **A `routes.provider.v1` add-in capability** for syncing curated, read-only
   route catalogs directly into the Routes panel, following the same patterns
   as `fleet.provider.v1`.

## What we have today

| # | Area | Today |
|---|---|---|
| T1 | Fleet voyage routes | `fleet.provider.v1` (`FleetVoyageAssignmentProto`) carries an optional per-vessel route (`waypoints`, `rtz_xml`, or `s421_payload`). `VoyageBindingService` decodes `waypoints` and `rtz_xml` into private `ProviderVoyageRoute` objects for `VoyageMonitor`—they never appear in the Routes panel, can't be checked or assigned to another vessel, and don't exist without an active vessel assignment. (`s421_payload` isn't decoded in `VoyageBindingService` yet.) |
| T2 | Read-only routes | `Route` (`Route.Received.cs`) already supports `IsReadOnly`, `RouteSource`, `LocalCheckSettings` (draft, squat, UKC, air draft, air gap, departure overlaid without mutating the route), `CheckSettingsStore`, and **Copy to edit** with `Origin` tracking and newer-edition notices. |
| T3 | Route source identity | `RouteSource` assumes a local file (`FilePath`, `FileName`, `CheckSettingsKey`). `ReceivedRoutesService` tracks S-421 datasets and RTZ files by file path. |
| T4 | Route map rendering | `RouteOverlayScene.Build` draws every route in `RouteCollection` (active in accent, inactive in muted grey, plus `highlighted` for a selected fleet vessel's route). There is no per-route map visibility toggle. |
| T5 | Routes panel list | `RoutesView.axaml` renders `RoutesPanelViewModel.Routes` as a single flat `ListBox` capped at 200 px, with no grouping, filtering, or source management dialog. |
| T6 | Route collection updates | `RouteCollection.Add` always promotes the added route to `ActiveRoute` and raises `Changed` once per route. |

## Goals and non-goals

### Goals (v1)

- Let local add-ins and remote gRPC endpoints stream a synced catalog of
  curated routes (`routes.provider.v1`) using structured waypoints/legs,
  RTZ XML, or S-421 payloads.
- Keep add-in routes directly in the Routes panel so they work with Check
  passage, Assign to fleet vessel, Own ship follows, Copy to edit, Export, and
  MCP tools without an extra "open into workspace" step.
- Cache synced routes offline and mark them stale on disconnect, matching
  `FleetSyncService` and `FleetState`.
- Stop drawing every route in the Routes panel on the chart by default; show
  the active route plus any routes the user explicitly pins to the map.
- Keep the protocol and model clean so generated routes, route optimization
  APIs, and `host.routes.v1` can layer on later without breaking v1.

### Non-goals (v1)

- **Write-back to providers.** Contributed routes are read-only; editing forks
  a local owned copy via **Copy to edit**.
- **On-demand route generation or weather-routing RPCs.** Asking an add-in to
  compute a route between two ports is a request/response workflow better
  modeled as a separate RPC or capability later.
- **Viewport-filtered streaming (`UpdateArea`).** Curated fleet and company
  libraries are typically tens to low hundreds of routes; full snapshot +
  incremental sync is simpler for v1. Spatial filtering can be added as an
  optional client command later if regional AIS-mined corridor feeds need it.
- **`host.routes.v1` host-context service.** Letting add-ins read the host's
  routes is useful for alert add-ins later, but isn't required to contribute
  routes.

---

## P1. Route map visibility: Active + Pinned

Changing the default from "draw every route" to **Active + Pinned** solves
chart clutter for both local routes and synced add-in catalogs, and removes the
need for a separate "Route Library" staging area.

### Rules

A route in `RouteCollection` is drawn on the map when **any** of these hold:

1. **It's the active route** (`ReferenceEquals(route, routes.ActiveRoute)`).
   Selecting a route in the Routes panel previews it on the chart right away,
   and clicking **Zoom to route** or **Check passage** always shows it.
2. **It's pinned to the map** (`route.IsPinnedOnMap == true`), toggled via an eye
   or pin button on its row in the Routes panel. Pinned non-active routes draw
   in the existing muted `Inactive` style so the active route still stands out.
3. **It's highlighted by a selected fleet vessel** (`highlighted` in
   `RouteOverlayScene.Build`, #2151).
4. **It's being followed by own ship** (own-ship Track mode keeps its target
   route visible).

Switching away from an unpinned route hides it from the chart automatically.
Pinned routes stay on the chart while you inspect or edit other routes.

### Interaction with S-421 Native display mode

Received S-421 routes have a `RouteDisplayMode` (`Native` draws via the S-421
dataset; `Planning` draws via `RouteOverlayRenderer`). Visibility composes on
top of display mode:

- When a received S-421 route isn't visible under the rules above,
  `ReceivedRoutesService.SyncVisibility` hides its S-421 dataset layer too, and
  `RouteOverlayScene` skips it.
- When it becomes visible again (selected, pinned, or highlighted), it returns
  to its chosen `DisplayMode` (`Native` or `Planning`, or `Planning` + action
  points while checked).
- Toggling the S-421 dataset's eye in the Datasets panel still works: turning
  the dataset on pins the route in `Native` mode; turning it off when the route
  isn't active unpins it.

### Defaults and persistence

- **New local routes and manually imported files** start **unpinned** (they
  become active immediately when created or imported, so the user sees them at
  once; switching to another route keeps the map uncluttered unless pinned).
- **Synced add-in routes** always arrive **unpinned** and don't change
  `ActiveRoute`.
- **Persistence:** Owned routes store `IsPinnedOnMap` in `routes.json` (default
  `false` for existing files—no schema break). Received files and provider
  routes store pinned keys in `CheckSettingsStore` alongside
  `LocalCheckSettings`, keyed by `RouteSource.CheckSettingsKey`.
- **MCP tools:** `list_routes` includes `isPinnedOnMap` and `source` metadata;
  a new `set_route_pinned` (or `set_route_visibility`) tool toggles pinning.

See Frame 1 of [route-providers-mock.html](route-providers-mock.html).

---

## P2. Add-in protocol: `routes.provider.v1`

### Capability choice

Add a dedicated capability identifier in `AddinCapabilities`:

```csharp
public const string RouteProviderV1 = "routes.provider.v1";
```

Why a separate capability instead of adding routes to `fleet.provider.v1`:

- **Single-process composition.** SoundCharts already runs one process per
  add-in across all its capabilities. A fleet add-in that ships both fleets and
  standard routes declares `["fleet.provider.v1", "routes.provider.v1"]` and
  shares its upstream connection and auth options.
- **Non-fleet route sources.** Company SMS route repositories, RTZ/S-421 folder
  or Git sync add-ins, pilotage approach libraries, and shore/VTS route feeds
  shouldn't have to implement `FleetProvider`.
- **Clean separation of templates and voyages.** `routes.provider.v1` owns
  reusable route definitions; `fleet.provider.v1` owns active vessel-to-voyage
  assignments.

### Protobuf contract (`Protos/routes/v1/route_provider.proto`)

The service mirrors `fleet/v1/fleet_provider.proto`:

```protobuf
syntax = "proto3";

package encdotnet.s100.addins.routes.v1;

option csharp_namespace = "EncDotNet.S100.Addins.Protocol.Routes.V1";

// Route provider capability service ("routes.provider.v1"). Supplies a synced
// catalog of curated routes (company standard passages, fleet corridors,
// contingency routes) from external systems or repositories.
service RouteProvider {
  // Returns provider metadata and sync capabilities. Called without options
  // before opening a stream, so answer even when disconnected.
  rpc GetCapabilities(GetRouteCapabilitiesRequest) returns (RouteProviderCapabilities);

  // Bi-directional subscription stream. The host sends Subscribe first and may
  // send Refresh commands later; the provider streams full snapshots,
  // incremental updates, and status changes until the host cancels the call.
  rpc Stream(stream RouteClientCommand) returns (stream RouteServerEvent);
}

message GetRouteCapabilitiesRequest {}

message RouteProviderCapabilities {
  // Human-readable name of the route provider or upstream system.
  string provider_name = 1;
  // Set when the route data is synthetic, for a demonstration or a test.
  bool is_simulated = 2;
  // Whether this provider honours on-demand RouteRefreshRequest commands.
  bool supports_refresh_command = 3;
  // Suggested sync interval in seconds; 0 means no recommendation.
  int32 recommended_sync_interval_seconds = 4;
}

message RouteClientCommand {
  oneof command {
    RouteSubscribeRequest subscribe = 1;
    RouteRefreshRequest refresh = 2;
  }
}

message RouteSubscribeRequest {
  // Resolved configuration options (including secrets resolved by the host).
  map<string, string> config = 1;
}

message RouteRefreshRequest {
  // Optional human-readable reason (for example "user" or "scheduled").
  string reason = 1;
}

message RouteServerEvent {
  // When true, routes replace the host's entire state for this provider.
  // When false, entries are merged incrementally and removals are applied
  // by route_id before upserts.
  bool is_full_snapshot = 1;
  // Routes to upsert (or the full set when is_full_snapshot is true).
  repeated ContributedRouteProto routes = 2;
  // Route ids removed since the previous update (ignored on full snapshots).
  repeated string removed_route_ids = 3;
  // Stream status update, if any.
  optional RouteStreamStatusProto status = 4;
}

enum RouteCategory {
  ROUTE_CATEGORY_UNSPECIFIED = 0;
  // Routine company or fleet standard passage.
  ROUTE_CATEGORY_STANDARD = 1;
  // Alternate, weather, or emergency contingency route.
  ROUTE_CATEGORY_CONTINGENCY = 2;
  // Corridor derived from historical traffic or fleet tracks.
  ROUTE_CATEGORY_CORRIDOR = 3;
  // Recommended or optimised passage from a routing service.
  ROUTE_CATEGORY_RECOMMENDED = 4;
}

enum RouteLegGeometryProto {
  ROUTE_LEG_GEOMETRY_UNSPECIFIED = 0;
  ROUTE_LEG_GEOMETRY_LOXODROME = 1;
  ROUTE_LEG_GEOMETRY_GEODESIC = 2;
}

message ContributedRouteProto {
  // Stable unique identifier within this provider (1..128 characters).
  string route_id = 1;
  // Human-readable route name (1..200 characters).
  string name = 2;
  // Optional edition or revision number, matching S-421 routeEditionNo.
  optional int32 edition = 3;
  // Optional folder or group path for panel organization (for example "Standard Passages").
  string group = 4;
  // Optional category hint for filtering and subtle labeling.
  RouteCategory category = 5;
  // Optional free-form tags (for example "winter", "night-approved").
  repeated string tags = 6;
  // Optional fleet ids (matching FleetDefinition.id) this route is associated with.
  repeated string fleet_ids = 7;
  // Hint that the route is commonly run in both directions (ferries, shuttles).
  bool is_bidirectional = 8;

  // Optional route-level metadata (mirrors RouteInfo / S-421 RouteInfo).
  string author = 9;
  string description = 10;
  string departure_port_id = 11;
  string arrival_port_id = 12;
  optional int64 validity_start_unix_ms = 13;
  optional int64 validity_end_unix_ms = 14;
  optional int64 updated_at_unix_ms = 15;
  map<string, string> metadata = 16;

  // Optional route-level passage defaults inherited by legs.
  optional RoutePassageDefaultsProto defaults = 17;

  // Route geometry and leg details: supply structured waypoints (with optional
  // parallel legs), raw RTZ XML, or a raw S-421 GML payload. When more than
  // one is present, the host prefers structured waypoints, then rtz_xml, then
  // s421_payload (or parses rtz_xml/s421_payload and overlays catalog fields).
  repeated RouteWaypointProto waypoints = 18;
  // Optional leg attributes; when non-empty, length must equal waypoints.size - 1.
  repeated RouteLegProto legs = 19;
  // Optional raw IEC 61174 RTZ XML route document.
  optional string rtz_xml = 20;
  // Optional raw IHO S-421 route plan GML payload.
  optional bytes s421_payload = 21;
}

message RoutePassageDefaultsProto {
  optional double planned_speed_kn = 1;
  optional double port_xtd_m = 2;
  optional double starboard_xtd_m = 3;
  optional double draft_m = 4;
  optional double squat_m = 5;
  optional double required_ukc_m = 6;
  optional double air_draft_m = 7;
  optional double required_air_gap_m = 8;
}

message RouteWaypointProto {
  // WGS-84 latitude (-90..90) and longitude (-180..180) in decimal degrees.
  double latitude = 1;
  double longitude = 2;
  optional int32 number = 3;
  string name = 4;
  optional bool fixed = 5;
  optional double turn_radius_nm = 6;
}

message RouteLegProto {
  RouteLegGeometryProto geometry = 1;
  optional double planned_speed_kn = 2;
  optional double port_xtd_m = 3;
  optional double starboard_xtd_m = 4;
  optional double port_channel_limit_m = 5;
  optional double starboard_channel_limit_m = 6;
  optional double safety_contour_m = 7;
  optional double safety_depth_m = 8;
  optional double sog_min_kn = 9;
  optional double sog_max_kn = 10;
  optional double draft_m = 11;
  optional double static_ukc_m = 12;
  optional double dynamic_ukc_m = 13;
  optional double safety_margin_m = 14;
  string note = 15;
}

enum RouteStreamState {
  ROUTE_STREAM_STATE_UNKNOWN = 0;
  ROUTE_STREAM_STATE_CONNECTING = 1;
  ROUTE_STREAM_STATE_SYNCING = 2;
  ROUTE_STREAM_STATE_SYNCED = 3;
  ROUTE_STREAM_STATE_ERROR = 4;
}

message RouteStreamStatusProto {
  RouteStreamState state = 1;
  string message = 2;
  optional int64 last_synced_unix_ms = 3;
}
```

### Wire rules and validation

Following the conventions in [Add-in protocol](../addin-protocol.md):

- `GetCapabilities` answers without options before every `Stream` and names
  the provider in `provider_name`.
- The first command of `Stream` must be `subscribe`; otherwise the call ends
  with `INVALID_ARGUMENT`.
- The first message from the provider carries a `status`.
- On `is_full_snapshot = true`, the snapshot replaces all routes owned by that
  provider. On `is_full_snapshot = false`, `removed_route_ids` are removed
  first, then `routes` are upserted by `route_id`.
- **Host-side bounds (`AddinRouteFeedOptions`):**
  - `route_id`: 1..128 chars; `name`: 1..200 chars; `group`: ≤ 200 chars.
  - At least 2 valid finite WGS-84 waypoints (either directly or after parsing
    `rtz_xml` / `s421_payload`). When `legs` is non-empty, its count must equal
    `waypoints.Count - 1`.
  - All physical distances, speeds, and limits must be finite and non-negative
    (speeds strictly positive).
  - Default caps: up to 1,000 routes per provider, 2,000 waypoints per route,
    4 MiB per raw RTZ/S-421 payload. Invalid individual routes are logged and
    skipped without tearing down the stream.
- **Payload precedence:** If `rtz_xml` or `s421_payload` is supplied without
  `waypoints`, the host parses it with `RtzReader` / `S421Dataset` and overlays
  any non-empty catalog fields (`name`, `edition`, `group`, `tags`,
  `fleet_ids`, `category`, `is_bidirectional`) from `ContributedRouteProto`. If
  `waypoints` are supplied directly, the host maps them straight into a `Route`
  without XML/GML parsing overhead.

### Package layout

Mirrors the Fleet add-in stack one-for-one:

| Package | Role |
|---|---|
| `EncDotNet.S100.Addins.Protocol` | `routes/v1/route_provider.proto`, `AddinCapabilities.RouteProviderV1` |
| `EncDotNet.S100.Addins.Routes` | Host-side `AddinRouteFeed`, `AddinRouteFeedOptions`, `AddinRouteSnapshot`, `AddinContributedRoute`, exponential retry/backoff |
| `EncDotNet.S100.Addins.Sdk.Routes` | `RouteProvider<TOptions>`, `IRouteSession<TOptions>`, `ContributedRoute`, `RouteWaypointRecord`, `RouteLegRecord`, `AddRouteProvider<T>()` |
| `EncDotNet.S100.Addins.Sdk.Testing` | `RouteProviderConformance`, `RouteProviderTestClient` |
| `EncDotNet.S100.Addins.Templates` | Add `--capability routes` option to `dotnet new s100-addin` |
| `tools/EncDotNet.S100.Addins.Routes.Sample` | Dedicated deterministic sample add-in publishing Puget Sound fleet passages (standard, contingency, and bidirectional ferry routes) |

---

## P3. Viewer model, sync, and persistence

### Generalizing `RouteSource`

Today [RouteSource.cs](../../src/EncDotNet.S100.Viewer/Routing/RouteSource.cs)
represents only file-backed received routes. Generalize it with an explicit
origin kind so both file-backed and provider-backed read-only routes share one
code path:

```csharp
public enum RouteSourceKind
{
    File,
    Provider,
}
```

- **File source (`FilePath` set):** Unchanged behavior for S-421 datasets and
  RTZ files opened from disk (`CheckSettingsKey = "{routeId}|{edition}"` or
  `"file|{filePath}"`).
- **Provider source (`ProviderId` set):**
  - `ProviderId` (configured source id), `ProviderName`, `RouteId` (provider's
    stable id), `Edition`, `Group`, `Category`, `Tags`, `FleetIds`,
    `IsBidirectional`, `LastSyncedAt`, `IsStale`.
  - `CheckSettingsKey = "provider|{providerId}|{routeId}"` — intentionally
    omitting `Edition` so a vessel's local check settings and pin state survive
    routine minor updates from the provider.
  - `Route.Id` for a provider route uses a deterministic key
    (`$"provider:{providerId}:{routeId}"`), so `VoyageBindingService` bindings,
    active selection, and MCP calls remain stable across restarts and syncs.

### Non-activating batch sync on `RouteCollection`

Add a batch synchronization API on `RouteCollection` (used by
`RouteSyncService`):

- Upserts, updates-in-place, and removes routes belonging to one `providerId`
  inside a single notification scope (one `Changed` event at the end).
- **Never steals `ActiveRoute`.** If the active route is updated by the
  provider, it is refreshed in place (keeping `LocalCheckSettings` and
  `IsPinnedOnMap` intact). If the active route is removed by the provider,
  `RouteCollection` promotes the nearest remaining route as usual (and if Check
  passage was on for it, ends Check passage with an info toast, matching
  `ReceivedRoutesService.EndCheckIfChecked`).
- Skips mutating a route when its geometry, attributes, and metadata haven't
  changed, so `VoyageBindingService` doesn't reset underway progress on every
  periodic sync.

### `RouteSyncService` and offline cache

Mirrors `FleetSyncService` (`Services/DynamicSources/Ais/FleetSyncService.cs`):

- Manages one `AddinRouteFeed` per enabled `SavedRouteSource` (local add-in via
  `AddinHostManager` or remote gRPC endpoint via `AddinChannelFactory`, secrets
  from `ISecretStore`, trust state surfaced in the UI).
- **Persistence split:**
  - `routes.json` (`RoutePersistenceService`) continues persisting **owned
    routes only** (`!route.IsReadOnly`).
  - `ViewerSettings.Routes.Sources` persists configured `SavedRouteSource`
    definitions.
  - A dedicated offline cache file (`route-sources-cache.json` in
    `ViewerDataPaths`) stores the last synced routes per `sourceId` using the
    existing `RouteDocument` shape plus provider metadata.
- **Offline / error behavior:** On startup or when a source disconnects or
  reports `Error`, its cached routes stay in the Routes panel marked
  `IsStale = true` with the last sync time, so operators never lose standard
  passages mid-watch. Cached routes are removed only when the user explicitly
  disables/removes the source (or when the source connects and publishes a
  snapshot that omits them).
- **Respects `--ephemeral` (`ViewerSettings.IsReadOnly`):** Reads cached routes
  without writing back to disk.

### Interaction with `VoyageBindingService` and `FleetProvider`

- **Manual assignment:** Because provider routes live in `RoutesService.Routes`,
  **Assign to fleet vessel** works on them immediately. `VoyageBinding` stores
  `RouteId` (which is stable as `provider:{providerId}:{routeId}`) and
  resolves against `OpenRoutes` across restarts without needing a `RouteFilePath`.
- **Copy to edit + newer edition notice:** Copying a provider route creates an
  owned route with `Origin` pointing at the provider's `(ProviderId, RouteId,
  Edition)`. When the provider later publishes a higher `Edition`, the existing
  `Routes.Active.NewerEdition` banner in `RoutesView.axaml` tells the user that
  the source route has been updated.
- **Shared S-421 decoding:** Extract the RTZ + S-421 payload decoder into a
  shared helper used by both `RouteSyncService` and `VoyageBindingService`
  (closing the gap in T1 where `FleetVoyageAssignmentProto.s421_payload` isn't
  decoded yet).
- **Optional follow-up:** In a later pass, `FleetVoyageAssignmentProto` can
  allow an empty `waypoints` list when `route_id` matches a route contributed
  by a `routes.provider.v1` source, avoiding duplicate waypoint payloads across
  vessels on the same corridor.

---

## P4. Viewer UX

Mockups for all five surfaces live in
[route-providers-mock.html](route-providers-mock.html).

### Routes panel

1. **Header bar:** Add a **Route sources…** icon button (plug/server glyph)
   next to **Import route**, **Promote measurement**, and **Add route**. When a
   configured source has an error or needs trust review, show a small status
   dot on the button.
2. **Search and filter bar:** Shown whenever at least one route source is
   configured or total routes exceed 8.
   - Text filter matching route name, group, tags, and departure/arrival port.
   - Compact filter chips: **All**, **On map** (shows only active + pinned),
     **My routes**, plus a **Fleet** filter chip when managed fleets exist and
     routes carry `fleet_ids`.
3. **Grouped collapsible list:** Replaces the flat `ListBox` when route sources
   (or received files) are present, while keeping the list-above-detail
   splitter layout (raising default `MaxHeight` from 200 px to 280 px when
   grouped):
   - **My routes** (owned, editable)
   - **Received files** (opened S-421/RTZ files, omitted when empty)
   - One section per enabled route source, showing provider name, route count,
     and sync status (`Synced · 2m ago`, `Syncing…`, or amber `Offline · Stale`
     with a one-click refresh icon).
   - Within a provider section, routes with a `group` nest under collapsible
     subgroup headers (for example `Standard Passages`, `Contingency`).
4. **Route row:**
   - Leading icon: route glyph (or subtle double-arrow hint for
     `is_bidirectional`).
   - Middle: route name, meta line (`6 WP · 14.2 NM · Ed. 3`), and optional
     assigned fleet vessels line (`MV OLYMPIC SOUND`).
   - Trailing controls: **Pin on map (eye) toggle** (visible when pinned or on
     hover; filled accent when pinned, muted eye-off otherwise; subtle dot
     tooltip when currently shown only because it's active) + **More (`…`)**
     menu.
5. **Provider route context menu:**
   - **Pin on map / Unpin from map**
   - **Own ship follows route**
   - **Assign to fleet vessel ▸**
   - **Copy to edit**
   - **Copy reversed to edit** (shown when `is_bidirectional` is true)
   - **Export…**
   - No **Rename**, **Reverse**, **Remove**, or **Close** (provider routes are
     managed by their source).
6. **Active route detail header (for provider routes):**
   - Replaces the rename pencil with a read-only pill (`Puget Sound Express` or
     `Provider`) and shows `Ed. 3 · Standard Passages · Synced 2m ago` (or an
     amber stale notice when offline, with a **Retry** link).
   - Shows `Tags` / `Fleets` chips when present, and reuses the existing
     **Passage** card (`LocalCheckSettings`), **Check passage** toggle, and
     **Copy to edit** button in the footer.

### Route sources dialog

Mirrors [FleetSourcesDialogView.axaml](../../src/EncDotNet.S100.Viewer/Views/FleetSourcesDialogView.axaml):

- Top toolbar: **Add add-in…**, **Add remote endpoint…**, **Find add-ins**,
  **Open folder**.
- Inline add/edit form: add-in picker filtered to `routes.provider.v1`, display
  name, remote endpoint URL + **Test** button (probes `GetManifest` +
  `RouteProvider.GetCapabilities`), declarative `SourceOptionEditor` fields
  from `addin.json`, and **Enabled** toggle.
- Configured source cards: local/remote icon, display name, enable switch,
  target/addin id, live status dot (`Synced · 14 routes`, `Syncing…`,
  `Error · showing 14 cached routes`, `Disconnected`), last synced timestamp,
  simulated note when `is_simulated`, and **Sync now**, **Review…**, **Edit**,
  **Remove** actions.

---

## Alternatives considered

| Alternative | Why rejected |
|---|---|
| Extend `fleet.provider.v1` with `repeated FleetRouteProto routes` | Couples route libraries to fleet management; forces non-fleet route providers (RTZ/S-421 repositories, VTS feeds, weather routers) to implement `FleetProvider`, and buries route source management inside Fleet sources. |
| Put add-in routes in a separate "Route Library" panel requiring *Open as route* | Adds an extra staging step before checking or assigning a route. Once map visibility is decoupled from Routes panel membership (P1), living directly in the Routes panel is simpler and matches how synced fleets live in `FleetState`. |
| Pure explicit eye toggle where selecting a route doesn't show it on the map | Makes browsing a 30-route catalog tedious—every click to inspect a route would require a second click on the eye before seeing where it runs on the chart. Active + Pinned gives zero-click preview while keeping the chart clean. |
| Persist provider routes inside `routes.json` | Mixes user-authored state with remote synced cache, complicates `--ephemeral` and source removal, and risks leaving orphaned routes if a source is deleted. A separate offline cache file matches `FleetState`. |

---

## Decisions

1. **Owned-route default for P1:** Existing saved owned routes start unpinned
   (uniform Active + Pinned rule everywhere; no special migration needed).
2. **Bidirectional routes (`is_bidirectional`):** v1 limits reversal on
   provider routes to **Copy reversed to edit** rather than assigning a reversed
   direction directly to a fleet vessel without copying.
3. **Sample add-in packaging:** Ship a dedicated
   `tools/EncDotNet.S100.Addins.Routes.Sample` project to keep the sample and
   documentation straightforward.

---

## Implementation phases

1. **Phase 1 — Route map visibility (P1):** Add `IsPinnedOnMap` to `Route`,
   update `RouteOverlayScene` and `ReceivedRoutesService.SyncVisibility`, add
   per-row eye toggle in `RoutesView`, persist pin state, and update MCP route
   tools + tests.
2. **Phase 2 — Protocol, host feed, and SDK (P2):** Add `route_provider.proto`,
   `AddinCapabilities.RouteProviderV1`, `EncDotNet.S100.Addins.Routes`,
   `EncDotNet.S100.Addins.Sdk.Routes`, conformance tests in
   `Addins.Sdk.Testing`, and `Routes.Sample`.
3. **Phase 3 — Viewer sync, model, and UX (P3 & P4):** Generalize `RouteSource`,
   add batch sync to `RouteCollection`, implement `RouteSyncService` + offline
   cache + shared S-421/RTZ decoder, build `RouteSourcesDialogView`, and add
   grouping/filtering/badges to `RoutesPanelViewModel` and `RoutesView`.
4. **Phase 4 — Docs and templates:** Update `docs/addins.md`,
   `docs/addin-protocol.md`, `docs/route-planning.md`, and
   `EncDotNet.S100.Addins.Templates`.
