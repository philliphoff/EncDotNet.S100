# EncDotNet.S100.Addins.Fleet

Reads managed fleets, vessel profiles, and optional voyage assignments from a
`fleet.provider.v1` service: an add-in that runs in its own process, or a
service on another computer. See [Add-ins](../../docs/addins.md) and the
[add-in protocol](../../docs/addin-protocol.md#fleetproviderv1).

> Not for navigation.

## Types

| Type | Purpose |
| --- | --- |
| `AddinFleetFeed` | Keeps the service running while started, validates and merges full snapshots and incremental updates, and sends refresh requests. `ForAddin` takes an add-in of an `AddinHostManager`; `ForEndpoint` takes an address. |
| `AddinFleetSnapshot` | Immutable snapshot of the feed's `FleetDefinition` entries, `AddinFleetVoyage` entries, state, status message, and `LastSyncedAt`. |
| `AddinFleetVoyage` | Planned voyage assignment for a vessel: structured waypoints (convertible to `VoyageAssignment`), optional raw RTZ XML, or optional raw S-421 payload. |
| `AddinFleetWaypoint` | One planned waypoint with WGS-84 position, optional planned speed, ETA, and cross-track limits. |
| `AddinFleetCapabilities` | Capabilities reported by `GetCapabilities`. |
| `AddinFleetFeedState` | Stopped, connecting, syncing, synced, or waiting to try again. |
| `AddinFleetFeedOptions` | Retry waits and payload limits (max fleets, vessels, voyages, waypoints, metadata, RTZ/S-421 sizes). |
