# EncDotNet.S100.Addins.Sdk.Fleet

Serves the `fleet.provider.v1` capability from an add-in built with
[`EncDotNet.S100.Addins.Sdk`](../EncDotNet.S100.Addins.Sdk/README.md). The
add-in publishes managed fleet definitions, vessel profiles, and optional
voyage route assignments; the package handles the rest of the protocol:

- answers `GetCapabilities` without options;
- enforces that `Subscribe` is the first stream command and binds its options;
- ensures the first stream message carries a status;
- validates fleets, IMO numbers, vessel limits, and waypoints before sending;
- delivers `Refresh` commands through `RefreshRequested`, `WaitForRefreshAsync`,
  and `OnRefreshRequested`.

For the protocol rules, see
[Add-in protocol](../../docs/addin-protocol.md#fleetproviderv1). The sample is
`tools/EncDotNet.S100.Addins.Fleet.Sample`.

## Install

```bash
dotnet add package EncDotNet.S100.Addins.Sdk.Fleet
```

## Main types

- **`FleetProvider<TOptions>`:** the base class. Override `ProviderName` and
  `RunAsync(session, cancellationToken)`, and optionally `IsSimulated`,
  `SupportsVoyageRoutes`, `SupportsRefreshCommand`, `RecommendedSyncInterval`,
  `OnRefreshRequested`, and `StreamOptions`.
- **`IFleetSession<TOptions>`:** one subscription. `Options`, `Raw`,
  `PublishSnapshotAsync`, `PublishUpdateAsync`, `SetStatus`,
  `RefreshRequested`, and `WaitForRefreshAsync`.
- **`FleetDefinition` / `FleetVesselProfile` / `FleetVoyageAssignment` / `FleetWaypoint` / `FleetDelta`:**
  self-contained SDK models using SI metric units (metres, metres per second)
  and knots for planned leg speed.

## Versions

| SDK release | Core protocol version | Capability |
|---|---|---|
| First release with this package | 1 | `fleet.provider.v1` |
