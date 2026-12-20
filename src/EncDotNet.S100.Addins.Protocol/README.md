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

## Child-process handshake

When launched locally by `EncDotNet.S100.Addins.Host`:

1. The host passes `--uds <socketPath>` and sets `S100_ADDIN_UDS_PATH=<socketPath>`.
2. The add-in binds its HTTP/2 gRPC server to that Unix Domain Socket and prints
   a single line starting with `READY` to stdout.
3. The host keeps stdin open for the add-in's lifetime; when stdin reaches EOF
   (or `Shutdown` is called), the add-in exits cleanly.
4. Stderr lines are forwarded to the host's `ILogger`.

## Identifiers and constants

- `AddinCapabilities`: the capability identifiers, the protocol version, the
  environment variable names and the `READY` prefix.
- `AddinIdentifiers.IsValid`: the rule for an add-in identifier, which the
  host and the SDK both check.
