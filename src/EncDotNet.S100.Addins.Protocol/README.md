# EncDotNet.S100.Addins.Protocol

Protobuf and gRPC contracts for EncDotNet.S100 out-of-process add-ins. Hosts
and add-ins both reference it. To write an add-in in .NET, use
[`EncDotNet.S100.Addins.Sdk`](../EncDotNet.S100.Addins.Sdk/README.md), which
handles the handshake below. For how add-ins work, see
[Add-ins](../../docs/addins.md).

## Services

- **`encdotnet.s100.addins.v1.AddinHost`** (`Protos/addin/v1/addin.proto`):
  Implemented by every add-in. Exposes `GetManifest` (identity, capabilities,
  and declarative `OptionFieldSchema` configuration fields), `ValidateConfig`,
  `CheckHealth`, and `Shutdown`.
- **`encdotnet.s100.addins.ais.v1.AisProvider`** (`Protos/ais/v1/ais_provider.proto`,
  capability `"ais.provider.v1"`): Bi-directional streaming AIS provider
  contract emitting batched position reports, static/voyage data, target-lost
  signals, and stream status updates.
- **`encdotnet.s100.addins.position.v1.PositionProvider`** (`Protos/position/v1/position_provider.proto`,
  capability `"position.provider.v1"`): Bi-directional streaming and optional
  one-shot own-ship position/heading provider contract emitting WGS-84 fixes,
  quality/accuracy metadata, standalone heading/ROT readings, and stream status.
- **`encdotnet.s100.addins.sonar.v1.SonarProvider`** (`Protos/sonar/v1/sonar_provider.proto`,
  capability `"sonar.provider.v1"`): Server-streaming sonar provider contract
  sending pings in the transducer's frame, with optional motion, and stream
  status. The host places the pings.
- **`encdotnet.s100.addins.alerts.v1.AlertsProvider`** (`Protos/alerts/v1/alerts_provider.proto`,
  capability `"alerts.provider.v1"`): Bi-directional streaming contract in
  which the add-in raises and clears alarms, warnings and cautions
  (MSC.302(87)) and reports status, and the host sends acknowledgements.

Host services are the other direction: the host serves them and an add-in
calls them, to read what the host knows. An add-in lists the ones it reads in
`addin.json` (`hostServices`) and in `GetManifest` (`host_services`). See
[Host services](../../docs/addin-protocol.md#host-services).

- **`encdotnet.s100.host.v1.HostInfo`** (`Protos/host/v1/host_info.proto`):
  Served to every add-in that declares a host service. `GetServices` lists
  the host's name and, for each service the add-in declared or the host
  serves, whether the add-in may call it, wasn't granted it, or the host
  doesn't have it.
- **`encdotnet.s100.host.v1.OwnShip`** (`Protos/host/v1/ownship.proto`,
  host service `"host.ownship.v1"`): `Get` returns the own ship's latest fix
  and the vessel's dimensions; `Watch` streams them when they change, no
  faster than the interval the add-in asks for.
- **`encdotnet.s100.host.v1.HostEnvironment`** (`Protos/host/v1/environment.proto`,
  host service `"host.environment.v1"`): `SampleDepth` returns every depth
  at up to 1,000 points, each with its source, datum and uncertainty, and
  with a time, the water level on it. `datasets_not_read` names the charts it
  needed and couldn't read.
- **`encdotnet.s100.host.v1.View`** (`Protos/host/v1/view.proto`, host
  service `"host.view.v1"`): `Get` and `Watch` for the area, scale and time
  each map shows, the active map and the palette.

Host services are the other direction: the host serves them and an add-in
calls them, to read what the host knows. An add-in lists the ones it reads in
`addin.json` (`hostServices`) and in `GetManifest` (`host_services`). See
[Host services](../../docs/addin-protocol.md#host-services).

- **`encdotnet.s100.host.v1.HostInfo`** (`Protos/host/v1/host_info.proto`):
  Served to every add-in that declares a host service. `GetServices` lists
  the host's name and, for each service the add-in declared or the host
  serves, whether the add-in may call it, wasn't granted it, or the host
  doesn't have it.
- **`encdotnet.s100.host.v1.OwnShip`** (`Protos/host/v1/ownship.proto`,
  host service `"host.ownship.v1"`): `Get` returns the own ship's latest fix
  and the vessel's dimensions; `Watch` streams them when they change, no
  faster than the interval the add-in asks for.
- **`encdotnet.s100.host.v1.HostEnvironment`** (`Protos/host/v1/environment.proto`,
  host service `"host.environment.v1"`): `SampleDepth` returns every depth
  at up to 1,000 points, each with its source, datum and uncertainty, and
  with a time, the water level on it. `datasets_not_read` names the charts it
  needed and couldn't read.
- **`encdotnet.s100.host.v1.View`** (`Protos/host/v1/view.proto`, host
  service `"host.view.v1"`): `Get` and `Watch` for the area, scale and time
  each map shows, the active map and the palette.

## Child-process handshake

When launched locally by `EncDotNet.S100.Addins.Host`:

1. The host passes `--uds <socketPath>` and sets `S100_ADDIN_UDS_PATH=<socketPath>`.
2. The add-in binds its HTTP/2 gRPC server to that Unix Domain Socket and prints
   a single line starting with `READY` to stdout.
3. The host keeps stdin open for the add-in's lifetime; when stdin reaches EOF
   (or `Shutdown` is called), the add-in exits cleanly.
4. Stderr lines are forwarded to the host's `ILogger`.
5. When the add-in declares host services and the host serves any, the host
   also sets `S100_ADDIN_HOST_UDS_PATH`, the socket its host services listen
   on, and `S100_ADDIN_HOST_TOKEN`, which the add-in sends in the
   `s100-addin-host-token` metadata of every call to them.

## Identifiers and constants

- `AddinCapabilities`: the capability identifiers, the protocol version, the
  environment variable names and the `READY` prefix.
- `AddinIdentifiers.IsValid`: the rule for an add-in identifier, which the
  host and the SDK both check.
- `AddinHostServices`: the host-service identifiers, `IsValidId` (the rule
  for one), the two environment variable names and the token metadata key.
