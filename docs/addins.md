# Add-ins

An add-in is a separate program that supplies data to SoundCharts, such as AIS
targets or own ship's position, without being built into it. It can be written
in any language that can serve gRPC; [Add-in protocol](addin-protocol.md) has
the rules it follows. This page explains how SoundCharts finds,
reviews, starts and talks to add-ins, and which packages take part. To write
one, see [Create an add-in](create-an-addin.md).

## How an add-in runs

SoundCharts runs each add-in as its own process and talks to it over gRPC:

```text
SoundCharts (host)                          Add-in process
──────────────────                          ──────────────
AddinDiscovery  reads addin.json
Review dialog   user allows the add-in
AddinHostManager  starts it when a feature
                  needs it ──── --uds <socket> ────►  listens on the socket
                           ◄──── READY <socket> ────  prints READY
OutOfProcAddinHost ── GetManifest ─────────────────►  AddinHost service
GrpcAisMessageSource ── AisProvider.Stream ────────►  capability service
                     ◄── batches of positions ─────
closes stdin, or Shutdown ─────────────────────────►  exits
```

The host is the gRPC client and the add-in is the server. Because the add-in is
a separate process, a crash in it doesn't take SoundCharts down, and SoundCharts
can start it with only the environment and secrets it was given.

## Packages

| Package | Used by | What it does |
|---|---|---|
| [`EncDotNet.S100.Addins.Protocol`](../src/EncDotNet.S100.Addins.Protocol/README.md) | Both sides | The `.proto` contracts and generated gRPC types, the capability identifiers and the handshake constants |
| [`EncDotNet.S100.Addins.Sdk`](../src/EncDotNet.S100.Addins.Sdk/README.md) | .NET add-ins | The listener, `READY` handshake and `AddinHost` service, typed options, identity and environment |
| [`EncDotNet.S100.Addins.Sdk.Ais`](../src/EncDotNet.S100.Addins.Sdk.Ais/README.md), [`.Position`](../src/EncDotNet.S100.Addins.Sdk.Position/README.md), [`.Sonar`](../src/EncDotNet.S100.Addins.Sdk.Sonar/README.md), [`.Alerts`](../src/EncDotNet.S100.Addins.Sdk.Alerts/README.md), [`.Fleet`](../src/EncDotNet.S100.Addins.Sdk.Fleet/README.md), [`.Routes`](../src/EncDotNet.S100.Addins.Sdk.Routes/README.md) | .NET add-ins | A provider base class per capability: the add-in reports records, and the package follows the capability's protocol |
| [`EncDotNet.S100.Addins.Sdk.Testing`](../src/EncDotNet.S100.Addins.Sdk.Testing/README.md) | Add-in tests | Runs or starts an add-in, test clients per capability, fake host services, and conformance suites that work with an add-in in any language |
| [`EncDotNet.S100.Addins.Templates`](../src/EncDotNet.S100.Addins.Templates/README.md) | Add-in authors | `dotnet new s100-addin`, a project that serves the AIS, position, sonar, alerts, fleet or routes capability |
| [`EncDotNet.S100.Addins.Host`](../src/EncDotNet.S100.Addins.Host/README.md) | Hosts | Discovery, fingerprints, the trust store, process start, supervision and restart, secret scoping |
| [`EncDotNet.S100.Addins.Ais`](../src/EncDotNet.S100.Addins.Ais/README.md) | Hosts | `GrpcAisMessageSource`, which turns an `ais.provider.v1` add-in into an `IAisMessageSource` |
| [`EncDotNet.S100.Addins.Position`](../src/EncDotNet.S100.Addins.Position/README.md) | Hosts | `GrpcPositionSource`, the same for `position.provider.v1` |
| [`EncDotNet.S100.Addins.Sonar`](../src/EncDotNet.S100.Addins.Sonar/README.md) | Hosts | `GrpcSonarSource`, an `ISonarSource` over `sonar.provider.v1` |
| [`EncDotNet.S100.Addins.Alerts`](../src/EncDotNet.S100.Addins.Alerts/README.md) | Hosts | `AddinAlertFeed`, which holds the alerts of an `alerts.provider.v1` add-in and sends acknowledgements |
| [`EncDotNet.S100.Addins.Fleet`](../src/EncDotNet.S100.Addins.Fleet/README.md) | Hosts | `AddinFleetFeed`, which syncs read-only fleets, vessel profiles and optional voyage assignments from a `fleet.provider.v1` add-in or endpoint |
| [`EncDotNet.S100.Addins.Routes`](../src/EncDotNet.S100.Addins.Routes/README.md) | Hosts | `AddinRouteFeed`, which syncs curated read-only route catalogs from a `routes.provider.v1` add-in or endpoint |

## Capabilities

A capability is a gRPC service that an add-in serves, named with its version.
An add-in lists the capabilities it serves in `addin.json` and in its manifest,
and SoundCharts uses it only for those.

| Capability | Service | SoundCharts uses it as |
|---|---|---|
| `ais.provider.v1` | `encdotnet.s100.addins.ais.v1.AisProvider` | An AIS input, in the Library under **Live feeds** > **AIS targets** |
| `position.provider.v1` | `encdotnet.s100.addins.position.v1.PositionProvider` | An own-ship position input, in **Settings** > **Vessels** |
| `sonar.provider.v1` | `encdotnet.s100.addins.sonar.v1.SonarProvider` | A sonar input, in **Sonar inputs**. See [Live sonar](live-sonar.md#use-an-add-in). |
| `alerts.provider.v1` | `encdotnet.s100.addins.alerts.v1.AlertsProvider` | Alarms, warnings and cautions, shown as notifications once **Raise alerts** is on for the add-in in **Settings** > **Add-ins**. Acknowledging or closing a notification acknowledges the alert. |
| `fleet.provider.v1` | `encdotnet.s100.addins.fleet.v1.FleetProvider` | Read-only managed fleets, vessel profiles and optional voyage route assignments in the **Vessels** panel via **Fleet sources…**. SoundCharts caches the last synced fleets offline while a source is disconnected. See [Fleet and voyage monitoring](fleet-monitoring.md#receive-fleets-from-fleetproviderv1). |
| `routes.provider.v1` | `encdotnet.s100.addins.routes.v1.RouteProvider` | Curated read-only route catalogs in the **Routes** panel via **Route sources…**. SoundCharts caches the last synced routes offline while a source is disconnected. |

Every add-in also serves `encdotnet.s100.addins.v1.AddinHost`:

| Call | What the add-in returns |
|---|---|
| `GetManifest` | Its identity, protocol version, capabilities and options |
| `ValidateConfig` | Whether a set of option values is valid, and why not |
| `CheckHealth` | Serving, degraded or not serving, with a message |
| `Shutdown` | Nothing; the add-in then stops |

## Host services

An add-in can also read from SoundCharts through the host services, gRPC
services that SoundCharts serves to its add-ins. Each is a permission the user
grants when allowing the add-in.

| Service | What the add-in reads |
|---|---|
| `host.ownship.v1` | Own ship's position, course, speed, heading and rate of turn, where the fix came from, and the vessel's dimensions |
| `host.environment.v1` | Every depth at given points, from S-102, the charts and the sonar, with where each came from, and the water level on each at a time |
| `host.view.v1` | The area, scale and time each map shows, which map is active, and the palette |
| `host.fleet.v1` | Managed fleets, vessel presence and kinematics, assigned voyage adherence and passage risk, and active fleet alerts |

An add-in lists the services it reads in `hostServices` in `addin.json`.
SoundCharts serves them on a second socket for each start, with a token, and
refuses a call to a service the add-in didn't list. Remote endpoints get no
host services. See [Host services](addin-protocol.md#host-services) for the
rules. A .NET add-in reads them through `IHostContext`; see
[Read from SoundCharts](create-an-addin.md#read-from-soundcharts).

## The add-ins folder and addin.json

SoundCharts looks for add-ins in its add-ins folder. To open it, choose
**Settings**, then **Add-ins**, then **Open add-ins folder**. Each add-in is a
subfolder with an `addin.json` file:

```json
{
  "id": "example.harbour-ais",
  "version": "0.1.0",
  "displayName": "Harbour AIS",
  "publisher": "Example Marine",
  "executable": "dotnet",
  "arguments": ["HarbourAis.dll"],
  "capabilities": ["ais.provider.v1"],
  "options": [
    { "name": "Interval", "label": "Update interval", "kind": "duration", "defaultValue": "00:00:02" },
    { "name": "ApiKey", "label": "API key", "kind": "secret" }
  ]
}
```

`id`, `version`, `executable` and `capabilities` are required. `executable` is
a command, or a path relative to the add-in's folder. The other fields, and the
rules for each, are in
[Static addin.json contract](design/addins-discovery-and-trust.md#2-static-addinjson-contract).

An add-in built with the .NET SDK gets its `addin.json` from the build; see
[Install it in SoundCharts](create-an-addin.md#7-install-it-in-soundcharts).

SoundCharts reads `addin.json` without running anything. When it starts the
add-in, it calls `GetManifest` and refuses the add-in if the identifier
differs, if the add-in reports a capability that `addin.json` doesn't list, if
it reports different host services, or if it asks for a secret that
`addin.json` doesn't declare.

## Review and trust

Finding an add-in only lists it. It doesn't run until the user allows it:

1. **Settings** > **Add-ins** lists each add-in found, with the state
   **New add-in · not run yet**.
2. **Review…** shows its publisher, version, identifier, services, what it
   reads from SoundCharts, program, folder, SHA-256 fingerprint, the settings
   it asks for and its environment variables.
3. **Run add-in** allows it; **Don't run** blocks it.

The fingerprint covers every file in the add-in's folder. If any file changes,
the add-in shows **Files changed · review again** and doesn't run until it's
reviewed again. An add-in must therefore never write to its own folder; it
gets a data folder for that (see [Environment](#environment)).

For automated runs, `--allow-addin <id>` on the SoundCharts command line
allows an add-in, and the host services it lists, for that run without asking
and without saving the decision.
`--addin-dir <path>` adds a folder to look in for that run: a folder with an
`addin.json`, or a folder of add-in folders. SoundCharts looks there before
its own add-ins folder, so an add-in you're building replaces an installed
copy with the same id. Together they start SoundCharts with an add-in's build
output, without reviewing each rebuild:

```bash
SoundCharts --addin-dir ./bin/Debug/net10.0 --allow-addin example.harbour-ais
```

## Start, run and stop

SoundCharts doesn't start an allowed add-in when it starts. A feature that
uses the add-in takes a lease on it, for example the AIS layer while the
add-in's input is on. The first lease starts the process; releasing the last
one stops it. One process serves every capability of an add-in.

To start an add-in, SoundCharts:

1. checks the fingerprint again, so a change made after the review is caught;
2. runs `executable` with `arguments`, then `--uds <socket>`, and sets
   `S100_ADDIN_UDS_PATH` to the same socket path;
3. waits for a line on standard output that starts with `READY`;
4. calls `GetManifest` and checks it against `addin.json`.

While the add-in runs, SoundCharts writes each line of its standard error to
its own log and keeps its standard input open. To stop it, SoundCharts calls
`Shutdown` and closes standard input; the add-in must exit when standard input
ends, so that it doesn't outlive SoundCharts. If the add-in crashes,
SoundCharts starts it again after a growing delay, up to a limit.

## Options and secrets

An add-in declares its options in `addin.json` and its manifest. SoundCharts
shows them in the input's settings form, checks them with `ValidateConfig`,
and sends their values in the capability's subscribe command as a map of
strings. The kinds are text, secret, boolean, integer, number, duration (such
as `00:00:10`), URL and choice.

SoundCharts keeps secret values in its secret store, scoped to the add-in
(`addin.<id>.<option>`), and never shows them. A secret can also come from an
environment variable `S100_ADDIN_<ID>_<OPTION>` on SoundCharts' computer.

## Environment

SoundCharts starts an add-in with a reduced environment: only variables the
operating system and runtimes need, the variables listed under `environment`
in `addin.json`, and these:

| Variable | Value |
|---|---|
| `S100_ADDIN_UDS_PATH` | The socket to listen on |
| `S100_ADDIN_DATA_DIR` | A folder the add-in may write to, outside its own folder |
| `S100_ADDIN_HOST_UDS_PATH`, `S100_ADDIN_HOST_TOKEN` | Where to call the [host services](#host-services), and the token; only for an add-in that lists one |

API keys and other credentials in SoundCharts' environment don't reach the
add-in.

## Remote endpoints

An AIS, position, sonar, fleet or route provider can also run on another computer, or on this one
outside SoundCharts' control. The user adds it by address with
**Remote endpoint** (or **Add remote endpoint** in **Fleet sources…** or **Route sources…**). SoundCharts doesn't start or review it, and sends it no
secrets from environment variables. Outside `localhost`, the address must use
`https`.

An add-in built with the SDK serves as a remote endpoint when started with
`--port <number>`. With `--port 0` it picks a free port and prints its address
on the `READY` line.

## See also

- [Create an add-in](create-an-addin.md)
- [Add-in protocol](addin-protocol.md), the rules an add-in in any language follows
- [`s100 addin validate`](cli.md#addin-validate) and [`s100 addin probe`](cli.md#addin-probe), to check an add-in in any language as SoundCharts would
- [AIS vessel tracking](ais-tracking.md#connect-an-out-of-process-or-remote-grpc-ais-add-in)
- Design notes: [Target tracking, aggregated AIS and add-ins](design/ais-tracking-and-addins.md),
  [Add-in discovery, consent and lifecycle](design/addins-discovery-and-trust.md),
  [Add-in SDK for .NET](design/addin-sdk.md),
  [Add-in host-context services](design/addin-host-context.md) and
  [Route providers and route map visibility](design/route-providers.md)
