# EncDotNet.S100.Addins.Host

General out-of-process gRPC add-in host runtime for `EncDotNet.S100`.

## Features

- **Drop-in discovery (`AddinDiscovery`, `AddinManifestFile`):** Scans
  configured add-in directories for `addin.json` manifests describing local
  executables (any stack: .NET, Python, Go, Rust, Node).
- **Transport abstraction (`AddinChannelFactory`):** Opens `GrpcChannel`s over
  local Unix Domain Sockets (Linux, macOS, Windows 10/11) or remote HTTP/2 TLS
  endpoints.
- **Process supervision (`OutOfProcAddinHost`):** Manages startup `READY`
  handshake, protocol-version verification via `AddinHost.GetManifest`, stderr
  forwarding to `ILogger`, cross-platform orphan prevention via stdin EOF,
  exponential-backoff crash restarts with a circuit breaker, and graceful
  `Shutdown`.
- **Data-driven Settings UI (`AddinOptionSchemaMapper`):** Converts protobuf
  `OptionFieldSchema` entries into `SourceOptionField` descriptors consumed
  natively by `SourceOptionsForm` and `LiveFeedSettingsViewModel`.
