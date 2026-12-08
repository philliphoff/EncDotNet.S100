# EncDotNet.S100.Addins.Ais

Bridges out-of-process and remote gRPC `AisProvider` (`ais.provider.v1`) add-ins
into `IAisMessageSource` and `AggregatedAisFeatureSource`.

- `GrpcAisMessageSource` — implements `IAisMessageSource` over a bi-directional
  gRPC stream with automatic reconnection and live `TryUpdateAreas` filtering.
  An add-in that predates the `areas` field gets one box around all of them.
- `AisAddinManager` — discovers local drop-in AIS add-ins (`addin.json`),
  manages their `OutOfProcAddinHost` lifecycles, and registers remote HTTP/2
  gRPC AIS endpoints as `AisProviderEntry` instances.
