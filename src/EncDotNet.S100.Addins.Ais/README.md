# EncDotNet.S100.Addins.Ais

Bridges out-of-process and remote gRPC `AisProvider` (`ais.provider.v1`) add-ins
into `IAisMessageSource` and `AggregatedAisFeatureSource`.

- `GrpcAisMessageSource` — implements `IAisMessageSource` over a bi-directional
  gRPC stream with automatic reconnection and live `TryUpdateAreas` filtering.
  An add-in that predates the `areas` field gets one box around all of them.
  It keeps the add-in's manifest and says why a connection failed in
  `AisConnectionStatus.Failure`.
- `AisEndpointProbe` — connects to a remote endpoint once, within a time limit,
  and returns its manifest or the reason there isn't one. It sends no options,
  so no keys.

To run a local add-in, find it with `AddinDiscovery` and start it with
`OutOfProcAddinHost`, both in
[`EncDotNet.S100.Addins.Host`](../EncDotNet.S100.Addins.Host/README.md), then
give its channel to a `GrpcAisMessageSource`.

See [AIS vessel tracking](../../docs/ais-tracking.md) for how gRPC add-ins
plug into `AggregatedAisFeatureSource` and `AisDynamicFeatureSource`.
