# EncDotNet.S100.Addins.Position

gRPC adapter bridging `encdotnet.s100.addins.position.v1.PositionProvider` services (local supervised `OutOfProcAddinHost` processes over UDS or remote HTTP/2 TLS endpoints) into `EncDotNet.S100.DynamicSources.Position`.

## Types

- **`GrpcPositionSource`:** Implements `IPositionSource` with exponential-backoff reconnection, host supervision state mapping, streaming fixes and standalone heading/ROT readings, and one-shot `GetCurrentPositionAsync` (using the unary `GetCurrentPosition` RPC with automatic fallback to `Stream` if unimplemented).
- **`PositionEndpointProbe`:** Probes a remote gRPC endpoint's `AddinHost.GetManifest` without sending secrets and verifies `position.provider.v1`.
