# EncDotNet.S100.Addins.Host

General, capability-agnostic out-of-process gRPC add-in host runtime for `EncDotNet.S100`.
For how add-ins work, see [Add-ins](../../docs/addins.md); to write one, see
[`EncDotNet.S100.Addins.Sdk`](../EncDotNet.S100.Addins.Sdk/README.md).

## Features

- **Strict static discovery (`AddinDiscovery`, `AddinManifestFile`):** Scans
  configured add-in directories for `addin.json` manifests describing local
  executables (any stack: .NET, Python, Go, Rust, Node). Every manifest must
  declare `id`, `version`, `executable`, and a non-empty `capabilities` list
  (plus optional `publisher`, `description`, `options`, `environment` and
  `hostServices`) so
  hosts can identify and review add-ins without executing them.
- **Integrity fingerprinting & opt-in trust (`AddinFingerprint`, `IAddinTrustStore`, `JsonAddinTrustStore`, `IAddinVerifier`):**
  Computes a deterministic SHA-256 fingerprint over the add-in directory and
  enforces explicit user approval bound to identity, path, and content hash.
  Any file change invalidates trust until re-reviewed. Supports session-only
  allowances (`--allow-addin <id>`) and exposes an `IAddinVerifier` seam ready
  for future cryptographic signing. An allowed record also lists the host
  services the user granted; an add-in that declares one it doesn't list
  needs review again.
- **Lazy lease-based host manager (`AddinHostManager`, `IAddinLease`):**
  Shared across all capabilities. Never launches processes during discovery;
  starts an approved add-in lazily on `AcquireAsync` after re-verifying its
  fingerprint, shares one process across multiple capability leases, and shuts
  it down when the last lease is released or trust is revoked.
- **Environment & secret isolation (`OutOfProcAddinHost`, `AddinSecretScope`):**
  Scrubs inherited parent environment variables by default (passing only OS/runtime
  essentials, `S100_ADDIN_UDS_PATH`, a dedicated writable `S100_ADDIN_DATA_DIR`,
  and manifest-declared variables), enforces strict `addin.<id>.<option>`
  secret scoping, and restricts environment-variable secret overrides to
  `S100_ADDIN_<ID>_<OPTION>`.
- **Transport abstraction (`AddinChannelFactory`):** Opens `GrpcChannel`s over
  local Unix Domain Sockets (Linux, macOS, Windows 10/11) or remote HTTP/2 TLS
  endpoints. A remote endpoint must use `https`, except on `localhost`,
  `127.0.0.1` or `[::1]`.
- **Process supervision (`OutOfProcAddinHost`):** Manages startup `READY`
  handshake, runtime manifest cross-checking against `addin.json`, stderr
  forwarding to `ILogger`, cross-platform orphan prevention via stdin EOF,
  exponential-backoff crash restarts with a circuit breaker, and graceful
  `Shutdown`.
- **Host services (`AddinHostServiceCatalog`, `AddinHostServiceDefinition`, `AddinCaller`):**
  A host lists the services it serves in `OutOfProcAddinOptions.HostServices`.
  For an add-in that declares any, each launch serves them on a second Unix
  domain socket in a private folder, with a token only that process gets.
  Calls without the token are refused, and calls to a service the add-in
  didn't declare are refused and logged. `HostInfo` is always served.
  `AddinHostServiceDefinition.OwnShip` serves `host.ownship.v1` from an
  `IHostOwnShipSource`, which the host implements; the add-in never gets back
  a fix it supplied itself. `AddinHostServiceDefinition.Environment` serves
  `host.environment.v1` from an `IHostEnvironmentSource`, and
  `AddinHostServiceDefinition.View` serves `host.view.v1` from an
  `IHostViewSource`. `AddinHostServiceDefinition.Create` adds any other
  gRPC service, which reads its caller with `ServerCallContext.GetAddinCaller`.
- **Data-driven Settings UI (`AddinOptionSchemaMapper`):** Converts static
  `AddinManifestFile` options or protobuf `OptionFieldSchema` entries into
  `SourceOptionField` descriptors consumed natively by `SourceOptionsForm`.
