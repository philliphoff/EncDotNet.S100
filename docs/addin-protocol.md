# Add-in protocol

This page lists what SoundCharts expects of an out-of-process add-in, in any
language: how it's started and stopped, its environment, and the rules for
each capability that the `.proto` files don't state. For how add-ins fit
together, see [Add-ins](addins.md). For a .NET add-in, the
[SDK](../src/EncDotNet.S100.Addins.Sdk/README.md) follows these rules for you.

The `.proto` files are in
[`src/EncDotNet.S100.Addins.Protocol/Protos`](https://github.com/philliphoff/EncDotNet.S100/tree/main/src/EncDotNet.S100.Addins.Protocol/Protos).
The protocol version is `1`.

## Start

SoundCharts runs the add-in's `executable` with its `arguments` from
`addin.json`, in the add-in's folder, and adds two arguments:

```text
--uds <socket path>
```

| Step | What the add-in does | Limit |
|---|---|---|
| 1 | Listens for gRPC over HTTP/2 without TLS on the Unix domain socket at the path. Deletes a file left at the path by an earlier run first. | |
| 2 | Prints one line on standard output, `READY <address>`, once it accepts connections. `<address>` is the socket path. | 15 seconds from the start |
| 3 | Answers `AddinHost.GetManifest`. SoundCharts checks the answer against `addin.json`. | 15 seconds after `READY` |

If the add-in exits, doesn't print `READY` or doesn't answer in time,
SoundCharts stops it and reports that it didn't start.

### Arguments and environment variables

| Name | Value |
|---|---|
| `--uds <path>` | The socket to listen on. Always the last two arguments. |
| `S100_ADDIN_UDS_PATH` | The same socket path. |
| `S100_ADDIN_DATA_DIR` | A folder the add-in may write to. It's outside the add-in's folder, which the add-in must never write to: a change there changes its fingerprint. |
| `S100_ADDIN_HOST_UDS_PATH` | The socket on which SoundCharts serves the [host services](#host-services). Set only when the add-in declares one. |
| `S100_ADDIN_HOST_TOKEN` | The token to send with each call to a host service. A new one for each start. |
| `--port <number>` | Not passed by SoundCharts. An add-in may accept it to listen on `localhost` instead of a socket, as a [remote endpoint](#remote-endpoints). With `0` it picks a free port and gives `http://127.0.0.1:<port>` on its `READY` line. |

SoundCharts clears the rest of its environment. It passes on only these
variables, if they're set, and those listed under `environment` in
`addin.json`:

- operating system and locale: `PATH`, `LANG`, `LC_ALL`, `LC_CTYPE`, `TZ`,
  `HOME`, `USER`, `LOGNAME`, `TMPDIR`, `XDG_CONFIG_HOME`, `XDG_CACHE_HOME`,
  `XDG_RUNTIME_DIR`, `SYSTEMROOT`, `WINDIR`, `COMSPEC`, `PATHEXT`, `TEMP`,
  `TMP`, `USERPROFILE`, `APPDATA`, `LOCALAPPDATA`, `PROGRAMFILES`,
  `PROGRAMFILES(X86)`, `COMMONPROGRAMFILES`, `HOMEDRIVE`, `HOMEPATH`;
- network and certificates: `HTTP_PROXY`, `HTTPS_PROXY`, `NO_PROXY`,
  `ALL_PROXY`, `SSL_CERT_FILE`, `SSL_CERT_DIR`;
- libraries and runtimes: `DYLD_FALLBACK_LIBRARY_PATH`, `LD_LIBRARY_PATH`,
  `DOTNET_ROOT`, `DOTNET_HOST_PATH`, `DOTNET_MULTILEVEL_LOOKUP`,
  `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT`, `DOTNET_CLI_HOME`, `PYTHONHOME`,
  `VIRTUAL_ENV`.

`addin.json` can't set `S100_ADDIN_UDS_PATH`, `S100_ADDIN_DATA_DIR`,
`S100_ADDIN_HOST_UDS_PATH` or `S100_ADDIN_HOST_TOKEN`.

### Socket paths

The socket is in the user's temporary folder, with a name such as
`s100-1f2e3d4c5b6a7980.sock`. A socket path is limited to 104 bytes on macOS
and 108 on Linux; the host keeps it short, so don't move or rename it.
The host uses a Unix domain socket on Windows too.

## Run

| Stream | Use |
|---|---|
| Standard output | The `READY` line only. Other lines are logged at debug level. |
| Standard error | The add-in's log. SoundCharts writes each line to its own log. |
| Standard input | Kept open while SoundCharts wants the add-in. It sends nothing on it. |

SoundCharts starts an add-in when a feature first needs one of its
capabilities and stops it when none does. One process serves every
capability. Each feature opens its own calls on the socket.

## Stop

To stop the add-in, SoundCharts:

1. calls `AddinHost.Shutdown`, and waits up to 3 seconds for an answer;
2. closes the add-in's standard input;
3. waits up to 3 seconds for the process to exit, then kills it.

The add-in must exit after `Shutdown`, and when its standard input reaches
the end, so that it doesn't outlive SoundCharts. Then it deletes its socket.

### Exit codes and restarts

SoundCharts doesn't read the exit code. Any exit it didn't ask for counts as
a crash: it starts the add-in again after 0.5 seconds, doubling the wait each
time up to 30 seconds. After 5 crashes in a row it stops trying and shows the
add-in as faulted. An add-in that has run for 5 minutes starts the count
again.

Exit with `0` after a requested stop, and with any other code when the
add-in can't run, for example when it has nowhere to listen; the SDK uses
`1`. Write the reason to standard error first.

## AddinHost

Every add-in serves `encdotnet.s100.addins.v1.AddinHost`.

| Call | Rule |
|---|---|
| `GetManifest` | `protocol_version` is `1`. `id` matches `addin.json`, ignoring case. `capabilities` lists only those in `addin.json`, at least one. `host_services` lists the same services as `hostServices` in `addin.json`. A `secret` option must be declared as a secret in `addin.json`. |
| `ValidateConfig` | Answers whether the option values are valid, with a message for each problem. SoundCharts calls it before saving an input's settings. |
| `CheckHealth` | Answers `SERVING_STATUS_SERVING`, `SERVING_STATUS_DEGRADED` or `SERVING_STATUS_NOT_SERVING`, with a message. Not `SERVING_STATUS_UNKNOWN`. |
| `Shutdown` | Answers, then stops the add-in. |

An add-in ID uses ASCII letters, digits, `.`, `-` and `_`, starts with a
letter or digit, has no `..` and is at most 128 characters.

## Capabilities

Each capability's `Stream` call sends the option values, secrets included, as
a map of strings: `config` in the subscribe command or request. Numbers and
durations use the invariant culture; a duration is written like `00:00:10`. A
call whose values aren't valid ends with `INVALID_ARGUMENT` and a message for
the user.

When a provider can't reach its source, it reports a status and keeps the
call open; SoundCharts shows the status.

### ais.provider.v1

`encdotnet.s100.addins.ais.v1.AisProvider`, in `ais/v1/ais_provider.proto`.

- The first command of `Stream` must be `subscribe`. Otherwise the call ends
  with `INVALID_ARGUMENT`.
- A status arrives before or with the first reports.
- Positions are only sent in the `areas` of the subscribe command, or of the
  latest `update_area`. When `areas` is empty, `area` alone is one area, as an
  older host sends it. When both are empty, the area is everywhere. A box with
  its west edge east of its east edge crosses the antimeridian.
- Reports are only sent for the `mmsis` of the subscribe command or the latest
  `update_mmsis`. Empty means every target.
- `update_area` and `update_mmsis` take effect without a new call.
- No positions are sent when `include_positions` is false, and no static data
  when `include_static` is false.
- A heartbeat doesn't end the call.
- `GetCapabilities` answers without options. `source_kind` says whether the
  traffic is live, simulated or replayed, and SoundCharts asks before every
  `Stream`. An add-in that doesn't set it is taken for live.

### position.provider.v1

`encdotnet.s100.addins.position.v1.PositionProvider`, in
`position/v1/position_provider.proto`.

- The first command of `Stream` must be `subscribe`. Otherwise the call ends
  with `INVALID_ARGUMENT`.
- A status arrives before or with the first fix.
- Fixes are in range, from −90 to 90 and −180 to 180, and each is no older
  than the one before.
- `update_request` and heartbeats don't end the call.
- `GetCurrentPosition` answers with a fix, or ends with `UNIMPLEMENTED`; then
  SoundCharts subscribes and waits for the first fix instead.
- `source_kind` in `GetCapabilities` works as in
  [`ais.provider.v1`](#aisproviderv1). A fix with the quality
  `POSITION_FIX_QUALITY_SIMULATED` also marks a live provider as simulated.

### sonar.provider.v1

`encdotnet.s100.addins.sonar.v1.SonarProvider`, in
`sonar/v1/sonar_provider.proto`.

- `GetCapabilities` answers without options, before every `Stream`, and
  names the sonar in `model`.
- The first message of `Stream` carries a status.
- Pings arrive, unless the status is `ERROR`.
- In each ping, `max_range_metres` is more than 0, `sector_width_deg` is more
  than 0 and at most 360, and the arrays of returns have the same length. The
  optional arrays, `uncertainty_metres`, `confidence` and
  `is_in_water_target`, are either empty or the same length too.

### alerts.provider.v1

`encdotnet.s100.addins.alerts.v1.AlertsProvider`, in
`alerts/v1/alerts_provider.proto`. An alerts add-in watches for something,
often by reading the [host services](#host-services), and raises alerts that
the host shows.

- The first command of `Stream` must be `subscribe`. Otherwise the call ends
  with `INVALID_ARGUMENT`.
- A status arrives before or with the first alerts.
- An alert has an `id`, unique among the add-in's alerts and at most 128
  characters, a `severity` and a `title` of at most 120 characters. Its
  `text` is at most 1000 characters. The host refuses an alert without these,
  or with a position that isn't a latitude from −90 to 90 and a longitude from
  −180 to 180. A host holds at most 100 alerts from one add-in.
- Severities follow IMO's bridge alert management (MSC.302(87)): `ALARM`,
  `WARNING` and `CAUTION`.
- Raising an `id` that's already raised updates the alert. If its severity
  goes up, the user must acknowledge it again.
- An alert stays raised until the add-in clears it, by its `id` in `cleared`.
- The host sends `acknowledged` when the user acknowledges an alert. The
  add-in keeps the alert raised until the condition has gone.
- When the call ends, the host clears every alert of the add-in, and tries
  again after a wait of 1 s that doubles each time, up to 30 s.

### fleet.provider.v1

`encdotnet.s100.addins.fleet.v1.FleetProvider`, in `fleet/v1/fleet_provider.proto`.
A fleet provider supplies externally managed fleet definitions, vessel profiles,
and optional voyage route assignments.

- `GetCapabilities` answers without options, before every `Stream`, and names
  the provider in `provider_name`.
- The first command of `Stream` must be `subscribe`. Otherwise the call ends
  with `INVALID_ARGUMENT`.
- The first message of `Stream` carries a status.
- A full snapshot (`is_full_snapshot = true`) replaces the host's fleets and
  voyages for this provider; an incremental event (`is_full_snapshot = false`)
  applies removals then upserts.
- Each fleet has an `id` of at most 128 characters and a `name` of at most 200
  characters. Each vessel specifies a valid 7-digit IMO number, a positive MMSI,
  or both, with non-negative finite SI dimensions and operational limits.
- Each voyage specifies a canonical `vessel_key` (`imo:<7 digits>` or
  `mmsi:<digits>`), a `route_id`, and either structured WGS-84 waypoints, an
  RTZ XML payload, or an S-421 payload.
- A `refresh` command doesn't end the call.

### routes.provider.v1

`encdotnet.s100.addins.routes.v1.RouteProvider`, in
`routes/v1/route_provider.proto`. A route provider supplies a synced catalog of
curated, read-only routes—such as standard fleet passages, ferry crossings,
approaches or contingency corridors.

- `GetCapabilities` answers without options, before every `Stream`, and names
  the provider in `provider_name`.
- The first command of `Stream` must be `subscribe`. Otherwise the call ends
  with `INVALID_ARGUMENT`.
- The first message of `Stream` carries a status (`CONNECTING`, `SYNCING`,
  `SYNCED` or `ERROR`).
- A full snapshot (`is_full_snapshot = true`) replaces the host's route catalog
  for this provider; an incremental event (`is_full_snapshot = false`) applies
  `removed_route_ids` then upserts `routes`.
- Each route specifies a stable `route_id` (1 to 128 characters), a `name` (1 to
  200 characters), and either at least two structured WGS-84 `waypoints` (with
  optional parallel `legs` of length `waypoints.size - 1` and route-level
  `defaults`), an `rtz_xml` document, or an `s421_payload`.
- Optional catalog fields carry `edition`, `group`, `category` (`STANDARD`,
  `CONTINGENCY`, `CORRIDOR`, `RECOMMENDED`), `tags`, associated `fleet_ids`,
  `is_bidirectional` (enabling **Copy reversed to edit** in SoundCharts),
  author/port/validity metadata and arbitrary key/value `metadata`.
- A `refresh` command doesn't end the call.
- When a source disconnects or errors, the host retains its last synced routes
  offline marked stale until the source reconnects or the user disables or
  removes it.

## Host services

An add-in can read SoundCharts' context, such as own ship, through the host
services: gRPC services in `encdotnet.s100.host.v1`, in the `host/v1` folder
of the protocol, that SoundCharts serves and the add-in calls. Each is a
permission. The add-in lists the services it reads in `hostServices` in
`addin.json` and in `host_services` in `GetManifest`, and the user grants
them when allowing the add-in:

```json
{
  "id": "acme.depth-alarm",
  "capabilities": ["ais.provider.v1"],
  "hostServices": ["host.ownship.v1"]
}
```

A service identifier is `host.`, a name and a version, such as
`host.ownship.v1`. A scope after a `:`, such as `host.ownship.v1:dimensions`,
is reserved; SoundCharts refuses an `addin.json` that names one. Adding a
service to `hostServices` changes the add-in's fingerprint, so the user
reviews it again.

For an add-in that declares a service, SoundCharts serves the host services
on a second socket for each start, in a folder only the user can open, and
passes its path and a token in `S100_ADDIN_HOST_UDS_PATH` and
`S100_ADDIN_HOST_TOKEN`. The add-in connects to it as a gRPC client and sends
the token as the `s100-addin-host-token` metadata entry on each call.

| Call | Fails with |
|---|---|
| Without the token, or with a wrong one | `UNAUTHENTICATED` |
| To a service the add-in didn't declare | `PERMISSION_DENIED`, and SoundCharts logs it |
| To a service the host doesn't have | `UNIMPLEMENTED` |
| With arguments the service refuses, such as too many points | `INVALID_ARGUMENT` |

`HostInfo.GetServices` always answers. It gives the host's name and, for each
service the add-in declared or the host serves, whether it's
`HOST_SERVICE_STATUS_AVAILABLE`, `HOST_SERVICE_STATUS_NOT_GRANTED` or
`HOST_SERVICE_STATUS_NOT_IN_HOST`. The `s100` tool serves `HostInfo` alone, so
`s100 addin validate` and `s100 addin probe` can run an add-in that declares
host services.

A remote endpoint gets no host services.

A .NET add-in built with the SDK declares and calls the services through
`UseHostServices` and `IHostContext`; see
[Host context](../src/EncDotNet.S100.Addins.Sdk/README.md#host-context).

### host.ownship.v1

`encdotnet.s100.host.v1.OwnShip`, in `host/v1/ownship.proto`.

- `Get` answers with own ship now: its latest fix, if any, and the vessel's
  length, beam and antenna position.
- `Watch` sends own ship now, then again when it changes, no more often than
  `min_interval_ms`. `0` means once a second, and SoundCharts raises anything
  under 200 ms to 200 ms.
- A fix says where it came from: `mode` is `OWN_SHIP_FIX_MODE_LIVE` for a
  live position input, `OWN_SHIP_FIX_MODE_SIMULATED` for the simulator or a
  simulated input, or `OWN_SHIP_FIX_MODE_REPLAYED` for an input that plays back
  a recording. A fix from an input has its id and name. `is_stale` is true when the input stopped sending.
- There's no fix while own ship is switched off.
- A position add-in never gets its own fixes back. When own ship's fix came
  from the calling add-in, `fix` is unset and `fix_withheld` is true.
- SoundCharts has no draught or air draft for own ship yet, so
  `draught_metres` and `air_draft_metres` are unset.

### host.environment.v1

`encdotnet.s100.host.v1.HostEnvironment`, in `host/v1/environment.proto`.

- `SampleDepth` takes from 1 to 1,000 WGS 84 points and answers with one
  sample for each, in the same order. More, none, or a point outside
  ±90° and ±180° fails with `INVALID_ARGUMENT`.
- A sample says what the loaded charts show at the point (`water_mask`), and
  lists every depth there, not one: each S-102 surface's value, finest grid
  first; then each chart cell's dredged area and depth area, or its nearest
  sounding where it has neither, finest cell first; then the sonar's.
- Each value gives its kind, depth in metres (positive down; an area's
  minimum, with its maximum when charted), vertical datum, product, dataset
  and the grid cell or feature it came from, and the uncertainty when the
  data has one. `preferred` marks the one SoundCharts uses for the route
  check and the pick report: S-102 first, then a dredged area, a depth area
  and a sounding, from the finest chart.
- With `time_unix_ms`, each charted value has the water level at that time,
  from S-104 or a tide prediction: whether it applies to that value's datum,
  its height and where it came from, and `depth_with_water_level_metres`
  when it applies. Without a time, no water level is read.
- The sonar's value is there only while the sonar is on and has a confirmed
  depth at the point. `sonar_mode` says whether it's live, simulated or a
  recording, and `depth_reference` is `DEPTH_REFERENCE_WATERLINE` when
  SoundCharts couldn't reduce it to a datum. It's never preferred.
- SoundCharts doesn't report a survey date or zone of confidence yet.

### host.view.v1

`encdotnet.s100.host.v1.View`, in `host/v1/view.proto`.

- `Get` answers with each map SoundCharts shows (two when the map is split),
  which is active, and the palette.
- A map gives the area it shows (`extent`, with `east` less than `west`
  across the antimeridian), its scale at the centre, and its time. A map
  whose time follows the clock has `follows_clock` and its offset from the
  clock, `clock_offset_ms`, rather than a time; otherwise `time_unix_ms` is
  its time, unset when no time-dependent data is loaded.
- `Watch` sends the view now, then again when it changes, no more often than
  `min_interval_ms`. `0` means once a second, and SoundCharts raises anything
  under 250 ms to 250 ms: the view changes on every frame of a pan. The clock
  moving on doesn't change a map that follows it.

### host.fleet.v1

`encdotnet.s100.host.v1.Fleet`, in `host/v1/fleet.proto`.

- `Get` answers with SoundCharts' managed fleets (`fleets`), deduplicated fleet
  vessels (`members`), assigned voyages with adherence and underway passage-risk
  summaries (`voyages`), and active proactive fleet alerts (`alerts`), stamped
  with `updated_unix_ms`.
- `Watch` sends the current state now, then again when it changes, no more often
  than `min_interval_ms`. `0` means once a second, and SoundCharts raises
  anything under 500 ms to 500 ms.
- Each member reports its durable `vessel_key` (`imo:<7 digits>` or
  `mmsi:<digits>`), fleet memberships, IMO/MMSI, presence (`LIVE`, `STALE`,
  `SILENT`, `UNHEARD`), silence duration, latest known position and kinematics,
  and profile vs. AIS-reported draught discrepancy.
- Each voyage reports its adherence `status`, next waypoint index, cross-track
  error and limit, distance to go, progress fraction, estimated and planned
  arrival times, schedule variance, and underway passage-risk verdict and counts.
- Each alert reports its `alert_id`, `kind`, `severity`, operator `state`,
  headline, summary, optional position and route, and lifecycle timestamps.

## Remote endpoints

A user can add a provider by its address instead of having SoundCharts start
it; see [Remote endpoints](addins.md#remote-endpoints). Nothing under
[Start](#start), [Run](#run) or [Stop](#stop) applies to it. The rules for
`AddinHost` and the capabilities are the same.

## Check an add-in

The conformance suites of
[`EncDotNet.S100.Addins.Sdk.Testing`](../src/EncDotNet.S100.Addins.Sdk.Testing/README.md)
check the rules on this page. They connect to any add-in, whatever its
language: `AddinTestHost.StartProcessAsync` starts it as SoundCharts does.

## See also

- [Add-ins](addins.md)
- [Create an add-in](create-an-addin.md)
- [Fleet and voyage monitoring](fleet-monitoring.md)
- [Add-in discovery, consent and lifecycle](design/addins-discovery-and-trust.md)
- [Add-in host-context services](design/addin-host-context.md)
