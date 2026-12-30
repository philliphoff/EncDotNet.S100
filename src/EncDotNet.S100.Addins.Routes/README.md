# EncDotNet.S100.Addins.Routes

Host-side gRPC adapter for `routes.provider.v1` add-ins and remote endpoints.

`AddinRouteFeed` keeps a local add-in or remote endpoint connected, calls `GetCapabilities` and `Stream`, validates and merges full snapshots and incremental updates into an immutable `AddinRouteSnapshot`, sends on-demand `Refresh` commands, and retries with exponential backoff on failure.

Not for navigation.
