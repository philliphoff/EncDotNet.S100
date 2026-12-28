# Add-in host-context services

> Status: **Built** ([#2169](https://github.com/philliphoff/EncDotNet.S100/issues/2169)).
> Step 1 ([#2176](https://github.com/philliphoff/EncDotNet.S100/issues/2176)):
> the protocol, permissions and `host.ownship.v1`. Step 2
> ([#2177](https://github.com/philliphoff/EncDotNet.S100/issues/2177)):
> `host.environment.v1`'s `SampleDepth` and `host.view.v1`. Step 3
> ([#2178](https://github.com/philliphoff/EncDotNet.S100/issues/2178)):
> `alerts.provider.v1`. Step 4
> ([#2179](https://github.com/philliphoff/EncDotNet.S100/issues/2179)): the
> SDK host context, test services and a depth alarm sample. See
> [As built](#as-built).
> Builds on
> [Target tracking, aggregated AIS and add-ins](ais-tracking-and-addins.md),
> [Add-in discovery, consent and lifecycle](addins-discovery-and-trust.md) and
> [Add-in SDK for .NET](addin-sdk.md). Unlike the SDK, this changes the
> protocol, `addin.json` and the host.
>
> The open questions of the first draft were settled on 2026-12-20; see
> [Decisions](#decisions).

An add-in can supply data to SoundCharts, but it can't read anything from
SoundCharts. This note proposes a set of gRPC services that the host serves
to its add-ins, so that an add-in can read own ship, depths and other context,
and the permission each one needs.

## Problem

The add-in protocol goes one way. The add-in is the gRPC server, and the host
is the only client. The only viewer state an add-in sees is what a capability
sends it to do its job: the AIS areas and MMSI filter in `Subscribe`,
`UpdateArea` and `UpdateMmsis`, and the update rate in the position
capability's `UpdateRequest`.

Add-ins that can't be written today include:

- a depth or anchor alarm, which needs own ship and the depth under it;
- a logbook, which records own ship's position, course and speed;
- a provider that queries an online service for the area around own ship
  rather than around the view;
- a manufacturer's sonar add-in that needs own ship's motion
  ([Sonar inputs](sonar-inputs.md#add-ins) has the host place the pings, but
  an add-in may still want speed to set its ping rate).

## Constraints

- **Reading SoundCharts is a permission.** Own ship's position is personal
  data. An AIS add-in that sends requests to a web service shouldn't learn
  where the vessel is because it's installed. The user grants each kind of
  access when reviewing the add-in, as they allow the add-in to run today.
- **A remote computer can't ask for values from this one.** This is already
  the rule for remote endpoints' options and environment variables
  ([Target tracking, aggregated AIS and add-ins](ais-tracking-and-addins.md#soundcharts-viewer-integration)).
- **Values carry their basis.** A depth is only useful with its source,
  vertical datum and whether water level was applied. A depth in the wrong
  place, or on the wrong datum, is worse than none.
- **Not every host has every service.** The headless `s100` host has no own
  ship and no active route. An add-in must be able to tell a service that
  wasn't granted from one the host doesn't have.
- **No new way to change SoundCharts.** The first version is read-only.

## Proposal

### Transport

The host serves the host-context services on a second Unix domain socket for
each add-in process. It creates the socket in a folder that only the current
user can read, and passes its path to the add-in in
`S100_ADDIN_HOST_UDS_PATH`, next to the existing `S100_ADDIN_UDS_PATH`. The
add-in connects with an ordinary gRPC client.

Because each add-in process has its own socket, the host knows which add-in
is calling without a credential in each call. The host also passes a token,
`S100_ADDIN_HOST_TOKEN`, created for each launch, which the add-in sends as
call metadata. This guards against another local process that finds the
socket path.

The host doesn't create the socket for an add-in that was granted no
host-context service, and never for a remote endpoint.

### Services

Each service has its own identifier and version, as capabilities do, in the
package `encdotnet.s100.host.v1`. The name avoids `AddinHost`, which is the
service the add-in implements.

| Service | Calls | Built on |
|---|---|---|
| `host.ownship.v1` | `Get`; `Watch(min_interval)`. Position, COG, SOG, heading and rate of turn, the input the fix came from, and whether it's live, simulated or replayed. Vessel dimensions, draught and air draft | The own-ship position provider and vessel geometry; `get_own_ship` |
| `host.environment.v1` | `SampleDepth(points, time)`, `SampleWaterLevel(points, time)`, `SampleCurrent(points, time)` | Cross-section and navigability sampling, tide and current prediction, `sample_sonar_depth` |
| `host.view.v1` | `Get`; `Watch`. Visible areas, scale, view time and whether it follows the clock, display palette | The active map's viewport and the timeline |
| `host.passage.v1` | `Get`; `Watch`. Active route, next waypoint, ETA, the route check's findings | Route and passage services |
| `host.features.v1` | `Query(area, feature types)`: read-only features of the loaded datasets | `query_features`, `pick_features` |

Every reply has a `status`: available, not granted, or not available in this
host. `Watch` calls send the current value first, then a value when it
changes, no more often than `min_interval`. The host sets a lower limit on
that interval for each service.

### Depth values

The host reads the charts at the points first, whatever the map shows, and
`datasets_not_read` names those it couldn't read.

`SampleDepth` returns every value it has at a point, not one depth, each with:

- its source: a dataset and product, such as S-102 or an S-101 depth area,
  or a sonar input;
- for a charted depth, the vertical datum, the zone of confidence or
  uncertainty when the data has it, and the survey date;
- whether water level was applied, and from which S-104 dataset or tide
  station;
- for a range, such as an S-101 depth area, the minimum and maximum.

The add-in chooses which value to use. The SDK can offer a helper that
applies the same rule as SoundCharts' depth basis
([Depth basis indicator](depth-basis-indicator.md)).

### Own ship and position add-ins

A position-provider add-in that reads `host.ownship.v1` may read back its
own fixes. The host leaves out fixes that came from the calling add-in and
reports where the remaining fix came from.

### Permissions

`addin.json` gets a `hostServices` list:

```json
{
  "id": "acme.depth-alarm",
  "capabilities": ["alerts.provider.v1"],
  "hostServices": ["host.ownship.v1", "host.environment.v1"]
}
```

- The list is static and covered by the fingerprint. `OutOfProcAddinHost`
  checks that `GetManifest` lists the same services, as it does for
  capabilities.
- The Review dialog lists each service in plain words, such as "Reads your
  vessel's position, course and speed" and "Reads depths, tides and currents
  from your charts".
- The trust store records the granted services with the decision. An add-in
  whose list changes needs review again, like one whose files change.
- The host refuses a call to a service that wasn't granted with
  `PermissionDenied`, and logs it.
- `--allow-addin <id>` grants the add-in's declared services for that run.

A grant covers a whole service. The format reserves a scope after the
identifier, such as `host.ownship.v1:dimensions`, for a later split of a
service into separate grants. Own ship is the likely case: its position is
personal data, but its dimensions and draught aren't, and an add-in that
only needs a region could be given an approximate position. No scope is
defined in the first version, and the host rejects a manifest that names
one.

### Returning results

An add-in runs only while something holds a lease on it, such as the AIS
layer while it's on. An add-in that reads SoundCharts to raise an alarm, or to
record a log, has no capability through which to return its results, so
nothing would start it.

The first add-ins that use host-context services need at least one capability
that returns results and keeps the add-in running while it's switched on. The
proposal is `alerts.provider.v1`: the add-in sends alerts with a severity,
text, position and time, and SoundCharts shows them through its notifications
and lets the user acknowledge them. The `pick.contributor.v1` and
`dynamic_features.v1` capabilities from
[Data source and pick extensions](data-source-and-pick-extensions.md) would
also use host-context services.

### SDK

The [Add-in SDK](addin-sdk.md) gives an add-in an `IHostContext`:

```csharp
builder.UseHostServices(services => services.OwnShip().Environment());

public sealed class DepthAlarm(IHostContext host) : AlertProvider<DepthAlarmOptions>
{
    protected override async Task RunAsync(IAlertSession<DepthAlarmOptions> session, CancellationToken cancellationToken)
    {
        await foreach (var ship in host.OwnShip.WatchAsync(TimeSpan.FromSeconds(1), cancellationToken))
        {
            var depths = await host.Environment.SampleDepthAsync(ship.Fix.Latitude, ship.Fix.Longitude, cancellationToken: cancellationToken);
            // ...
        }
    }
}
```

- `UseHostServices` adds the services to the generated `addin.json` and
  `GetManifest`.
- `host.OwnShip.Status` says whether the service is available, not granted or
  not in this host.
- `Sdk.Testing` has test services, such as `host.Fakes.OwnShip.Set(...)`, and
  the conformance suites check that an add-in handles a service that isn't
  granted.

## Alternatives considered

- **Add context to each capability's commands.** This suits context the
  capability needs to work, as the AIS areas are. It doesn't let an add-in
  ask when it needs an answer, and every capability would repeat the same
  fields.
- **Let add-ins use the MCP server.** SoundCharts already serves 145 MCP
  tools, including `get_own_ship` and `sample_cross_section`. But the server
  is off by default, has no authentication, can't tell callers apart for
  permissions, and many of its tools change SoundCharts. Its replies are
  shaped for agents, not typed or streamed. The host-context services reuse
  the services behind those tools, such as `OwnShipMcpServices`, but not the
  MCP endpoint.
- **A stream that the host opens, carrying the add-in's requests.** This
  would work for remote endpoints too, without a second listener, but needs
  its own request and reply matching, cancellation and flow control on top of
  gRPC. Remote endpoints don't get host-context services in the first
  version, so the second socket is enough.

## Decisions

The questions left open in the first draft were settled on 2026-12-20.

1. **Transport.** A second socket for each local add-in, with a token for
   each launch. Remote endpoints get no host-context services. The services
   are defined in `.proto` files, so a carrier for remote endpoints, such as
   a stream that the host opens, can be added later without changing add-ins
   that use the socket. See [Transport](#transport).
2. **Permission detail.** One grant for each service, with scopes reserved in
   the format but not defined. See [Permissions](#permissions).
3. **First services.** `host.ownship.v1`, `host.environment.v1`'s
   `SampleDepth` and `host.view.v1`, with `alerts.provider.v1` to return
   results. `host.view.v1` lets a provider query around the visible area
   rather than only receive the AIS areas.
4. **Writes.** Read-only. `alerts.provider.v1` is the only way to return
   results. Changing own ship, routes or the display would need its own
   design and permission.

## As built

Step 1 ([#2176](https://github.com/philliphoff/EncDotNet.S100/issues/2176))
differs from the proposal in these ways:

- **`HostInfo`.** Every add-in that declares a host service also gets
  `encdotnet.s100.host.v1.HostInfo`. `GetServices` says, for each service the
  add-in declared or the host serves, whether it's available, not granted or
  not in this host. A call to a service the host doesn't serve fails with
  `UNIMPLEMENTED`, so an add-in can tell it apart from a refusal
  (`PERMISSION_DENIED`). The `s100` CLI serves `HostInfo` only.
- **An add-in's own fix.** When the fix comes from the calling add-in, the
  host doesn't send it and sets `fix_withheld`, rather than looking for
  another input's fix. SoundCharts takes own ship from one input at a time.
- **No fix while own ship is off** in SoundCharts.
- **The mode follows the input's kind.** A position input that is simulated or
  plays back a recording is `SIMULATED` or `REPLAYED`, not `LIVE` (#2236).
- **Draught and air draft** are in the protocol but SoundCharts leaves them
  unset; it doesn't record them yet.
- **SDK.** Step 1 adds only `AddinApplicationBuilder.AddHostService(id)`,
  which lists the service in the manifest. An add-in calls the generated
  client itself until step 4.
- **Server.** Each launch gets its own minimal Kestrel app
  (`WebApplication.CreateEmptyBuilder`) on its own socket, in a folder only
  the user can open, with an interceptor that checks the token and the grant.
- **Trust.** The trust record lists the granted services. A record that
  doesn't cover every declared service is treated as changed, so the add-in
  is reviewed again even if its fingerprint matches.
- **Clean-up.** The host deletes the socket folder when the add-in stops or
  the host shuts down. If the host is killed, the folder stays in the
  temporary directory.

Step 2 ([#2177](https://github.com/philliphoff/EncDotNet.S100/issues/2177))
differs in these ways:

- **Service name.** The gRPC service of `host.environment.v1` is
  `HostEnvironment`, not `Environment`, which would clash with
  `System.Environment` in a C# add-in.
- **Every value.** `IChartedDepthSource.SampleAll` lists each S-102 value
  and each covering cell's areas or sounding, from coarser cells too, so
  SoundCharts' choice is one of them, marked `preferred`.
- **Water level for each value.** It's resolved against each value's datum,
  since two cells can declare different datums. Without a time, none is read.
- **Sonar.** Only a confirmed sonar depth is listed, with whether it's live,
  simulated or recorded, and whether it's on a datum or below the waterline.
- **Survey date and zone of confidence** aren't reported yet: the chart
  indexes don't read them.
- **View time.** A map that follows the clock reports its offset from the
  clock instead of its time, so `Watch` doesn't send a state every second.
- **Watch limits.** 200 ms for own ship and 250 ms for the view.
  `SampleDepth` takes at most 1,000 points a call.

Step 3 ([#2178](https://github.com/philliphoff/EncDotNet.S100/issues/2178))
differs in these ways:

- **Where it's switched on.** The **Raise alerts** toggle is on the add-in's
  row in **Settings** > **Add-ins**, not in the Library, since an alerts
  add-in has no layer or feed to list. It can be switched on before the
  add-in is allowed, and takes effect once it is.
- **No options yet.** SoundCharts sends the defaults of the add-in's options,
  with secrets resolved; there's no editor for them, and no remote alerts
  endpoint in the UI. `AddinAlertFeed.ForEndpoint` reads one.
- **Severities.** Alarm, warning and caution after MSC.302(87). An alarm
  shows as an error notification and a warning as a warning, and both stay
  until acknowledged or cleared. A caution shows as information and goes by
  itself, which acknowledges it.
- **Acknowledging.** Closing a notification, or its **Acknowledge** button,
  acknowledges the alert with the add-in. An acknowledged alert shows again
  only if its severity goes up.
- **Limits.** The host refuses, and logs, alerts without an id, severity or
  title, with fields over their lengths or a position out of range, and new
  alerts past 100 from one add-in.
- **Ending.** When the call ends or fails, the host clears the add-in's
  alerts and calls again after 1 s, doubling up to 30 s.
- **SDK.** No provider base class yet: an add-in serves
  `AlertsProvider.AlertsProviderBase` from the generated code. The base class
  comes with step 4.

Step 4 ([#2179](https://github.com/philliphoff/EncDotNet.S100/issues/2179))
differs in these ways:

- **Status is asked for.** `GetStatusAsync()` on each client, not a
  `Status` property: it calls `HostInfo.GetServices` once and keeps the
  answer. It adds `NotDeclared` and `NoHost`, for an add-in run by hand or as
  a remote endpoint.
- **Protocol messages.** The clients return `OwnShipState`, `DepthSample` and
  `ViewState` from the protocol package rather than SDK records, so a new
  field reaches add-ins without an SDK change. `HostDepths` picks a depth from
  a sample.
- **Test services.** `FakeHostServices` is a separate object passed to
  `AddinTestHost.StartAsync` and `StartProcessAsync`, not `host.Fakes`, so the
  same services work for an add-in in another language. The conformance
  suites don't check how an add-in copes with a service that isn't granted:
  that's specific to each add-in, and `SetStatus` lets its own tests check it.
- **Alerts provider.** `EncDotNet.S100.Addins.Sdk.Alerts` has
  `AlertProvider<TOptions>`, and the `s100-addin` template an `alerts` choice.
  The sample is `tools/EncDotNet.S100.Addins.DepthAlarm.Sample`.

## Work breakdown

1. **Protocol and host.** `encdotnet.s100.host.v1` protos, the second socket
   and token, `hostServices` in `addin.json` and `GetManifest`, the trust
   store, the Review dialog and enforcement.
2. **First services.** `host.ownship.v1`, `host.environment.v1`
   (`SampleDepth`) and `host.view.v1` in SoundCharts, with status for the
   `s100` host.
3. **`alerts.provider.v1`.** Protocol, host adapter, SoundCharts
   notifications and acknowledgement.
4. **SDK.** `IHostContext`, `UseHostServices`, the test services and
   conformance checks, after the SDK steps in [Add-in SDK](addin-sdk.md).
5. **Docs.** The add-in protocol reference and a sample depth alarm add-in.
