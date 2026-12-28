# Multi-Source Own-Ship Position Inputs

This design note documents the architecture for Epic #2061 (Multi-Source Own-Ship
Position Inputs).

Builds on [Own ship without GPS: placing and steering it](own-ship-ux.md) (#2011,
which reserved **Position input** as a source in P4) and
[Target Tracking, Aggregated AIS, and Out-of-Proc gRPC Add-ins](ais-tracking-and-addins.md)
(#1997, which established the out-of-proc gRPC add-in host and multi-input
provider pattern).

## 1. Goals & Motivation

1. **Continuous live own-ship positioning:** Replace the placeholder **Position
   input** slot in the Own ship panel with live, multi-source positioning fed by
   shipboard and local sensors, driving every downstream consumer that already
   depends on `IOwnShipPositionProvider` (chart portrayal, AIS close-approach
   and watch-area logic, NMEA true-wind computation, status bar, and MCP).
2. **Unified multi-input priority & failover:** Mirror the AIS input model
   (`AggregatedAisFeatureSource` + ordered input list) with an ordered list of
   `0..N` position providers spanning built-in NMEA 0183, built-in `gpsd`,
   out-of-proc local/remote gRPC add-ins (`position.provider.v1`), and a planned
   in-proc OS Device Location backend.
3. **One-shot "My location" queries:** Support single-fix lookups on demand
   (e.g. "Move to ▾ › My location" or chart centering) without requiring own ship
   to remain continuously bound to a live sensor.
4. **Honest fix-loss and accuracy semantics:** Never silently dead-reckon or
   present a stale position as live. Surface loss of fix, staleness, and coarse
   network/Wi-Fi accuracy explicitly in the chart portrayal, panel, status bar,
   and MCP responses.
5. **Shared transport without coupled UI:** Allow AIS, Position, and Weather
   inputs to remain independently configurable in the UI while sharing a single
   underlying network socket or exclusive serial port when pointed at the same
   NMEA 0183 multiplexer.

## 2. Layered Data Flow

```text
  Built-in: NMEA 0183 (via NmeaLineHub) ───┐
  Built-in: gpsd (TCP JSON TPV/SKY) ───────┤
  Local Add-in (UDS, position.provider.v1) ┼──► AggregatedPositionProvider
  Remote Provider (gRPC over HTTP/2) ──────┤       │  priority failover, hybrid standby,
  Future: OS Device Location (in-proc) ────┘       │  failback hysteresis, heading supplement
                                                   ▼
                                       OwnShipPositionCoordinator
                                       (Simulated | AIS vessel | Position input)
                                                   │
                                                   ▼
                                        IOwnShipPositionProvider
                                      (Current, Updated, IsSimulated)
                                                   │
             ┌──────────────┬──────────────┬───────┴───────┬──────────────┬─────────┐
             ▼              ▼              ▼               ▼              ▼         ▼
       OwnShipSource    AisSource   NmeaOwnShipLink  Own ship panel  Status bar    MCP
       (hull, vector,  (CPA, watch    (true wind)    (live readout,  (GPS / NO  (get_own_ship)
        accuracy ring,  area, route                   locked helm)   FIX / STALE)
        stale styling)  encounters)
```

## 3. Core Library (`EncDotNet.S100.DynamicSources.Position`)

A UI-free core library defines the canonical position data model, connection
lifecycle, and provider contracts consumed by built-in drivers, gRPC add-in
adapters, and the aggregation layer.

### Data Model

- **`PositionFix`:** Immutable record representing one observed position fix:
  - `Latitude`, `Longitude` (WGS-84 decimal degrees).
  - `Timestamp` (sensor/UTC fix clock reported by the source) vs `ReceivedAt`
    (host wall-clock receipt timestamp via `TimeProvider`). Keeping both clocks
    distinct allows accurate age display alongside deterministic staleness
    checks that work cleanly on historical NMEA replay logs.
  - `CourseOverGround` (`Angle?`), `SpeedOverGround` (`Speed?`),
    `Heading` (`Angle?`, true heading), `RateOfTurnDegPerMin` (`double?`),
    `MagneticVariation` (`Angle?`).
  - `Quality` (`PositionFixQuality`: `Unknown`, `NoFix`, `Network`, `Autonomous`,
    `Differential`, `RtkFloat`, `RtkFixed`, `DeadReckoned`, `Simulated`),
    `HorizontalAccuracy` (`Length?`, 1-sigma / DRMS radius in metres),
    `Altitude` (`Length?`), `VerticalAccuracy` (`Length?`),
    `Hdop` (`double?`), `SatellitesInUse` (`int?`).
  - `ProviderId` (`string`), identifying the originating input for status,
    diagnostics, and UI attribution.
- **`HeadingReading`:** Lightweight record carrying standalone true `Heading`
  (`Angle`), optional `RateOfTurnDegPerMin`, optional `MagneticVariation`,
  `Timestamp`, `ReceivedAt`, and `ProviderId`. Supports dedicated compass or
  rate-gyro sensors (`HDT`, `HDG`, `ROT`) that do not produce latitude/longitude
  fixes.

### Connection Lifecycle

- **`PositionConnectionState`** enum:
  `NotStarted`, `Connecting`, `AcquiringFix`, `Connected`, `NoFix`,
  `PermissionDenied`, `Unavailable`, `WaitingToRetry`, `Restarting`, `Stopped`.
- **`PositionConnectionStatus`** record: carries the current
  `PositionConnectionState`, an optional human-readable error/reason message,
  `Failure` (`PositionConnectionFailure`), `IsAuthenticationFailure`,
  `RetryAt` (`DateTimeOffset?`), and add-in restart attempt counts.

### Provider Contracts

- **`IPositionSource`:**
  - `Metadata` (provider identity, display name, capability flags such as
    whether continuous streaming, one-shot queries, or heading-only readings are
    supported).
  - `Subscribe(PositionSubscriptionRequest)` returning an idle
    `IPositionSubscription` for continuous live fixes and heading updates. The
    driver connects only when the caller calls `Start()`.
  - `GetCurrentPositionAsync(PositionSubscriptionRequest?, CancellationToken)` for
    one-shot "My location" requests. Sources that do not expose a dedicated
    one-shot RPC can satisfy this via the default interface implementation by
    briefly subscribing until the first valid fix arrives or cancellation fires.
- **`IPositionSubscription` (`IAsyncDisposable`):**
  - `ConnectionStatus` (`PositionConnectionStatus`)
  - `ConnectionStatusChanged` event
  - `FixReceived` event (`PositionFix`)
  - `HeadingReceived` event (`HeadingReading`)
  - `Start()`: opens the stream or OS location session and begins raising
    events. Callers attach their handlers first, so no fix is raised with none
    attached. Idempotent; throws `ObjectDisposedException` after disposal.

## 4. Multi-Source Aggregation & Hybrid Standby (`AggregatedPositionProvider`)

`AggregatedPositionProvider` owns an ordered priority list of
`PositionProviderEntry` items and presents one unified live stream to the
viewer.

### Priority & Hybrid Standby (`PositionStandbyMode`)

Each `PositionProviderEntry` pairs an enabled `IPositionSource` with a
`PositionStandbyMode`:

- **`HotStandby`:** Kept subscribed continuously while live positioning is
  active. Used for passive, low-cost network or bus streams — NMEA 0183
  multiplexers, `gpsd`, and remote gRPC endpoints — so failover is immediate
  with zero reconnect delay and secondary compass/gyro streams remain available
  for heading supplementation.
- **`WakeOnFailover`:** Kept stopped while a higher-priority source is healthy,
  and started only when failover reaches its priority tier. Used for
  battery-intensive or process-heavy sources such as OS Device Location (GPS/Wi-Fi
  radios) and local out-of-proc add-ins.

Disabled entries are neither subscribed nor spawned.

### Failover, Staleness & Failback Hysteresis

- **Failover triggers:** The active provider yields to the next highest-priority
  available entry when it disconnects (`WaitingToRetry`, `Restarting`,
  `Unavailable`, `PermissionDenied`, `Stopped`), transitions to `NoFix`, or goes
  stale.
- **Host-clock staleness:** Staleness is measured exclusively against
  `PositionFix.ReceivedAt` using an injected `TimeProvider` (not sensor
  `Timestamp`). Historical NMEA replay files and streams with drifted device
  clocks therefore behave identically to live receivers instead of expiring
  immediately.
- **Failback hysteresis:** When a higher-priority source recovers, it must
  deliver a configured number of consecutive valid fixes over a stability window
  before reclaiming active status, avoiding rapid oscillation on intermittent
  links.
- **Wake-on-failover release cooldown:** After failing back from a
  `WakeOnFailover` source to a higher-priority provider, the fallback source is
  kept warm for a cooldown window before tearing down its child process or
  releasing OS location hardware, preventing thrashing across brief network
  blips.

### Optional Heading / ROT Supplementation

When the active GNSS fix omits `Heading` or `RateOfTurnDegPerMin` (for example,
an `RMC`/`GGA`-only receiver), `AggregatedPositionProvider` can supplement the
missing field(s) from another fresh `HotStandby` source that provides
`HeadingReading` or fix heading/ROT within a short freshness TTL. Primary
position, COG, and SOG always remain owned by the active provider.

### Fix-Loss & Coarse-Accuracy Policy

- **Freeze on total fix loss:** If every enabled source loses fix or becomes
  stale, `AggregatedPositionProvider` freezes at the last known fix and
  transitions its status to stale/no-fix. It **never** silently dead-reckons or
  reports a stale position as live.
- **Coarse fallback with explicit uncertainty:** Failover may fall through to
  enabled lower-priority sources — including coarse `PositionFixQuality.Network`
  / Wi-Fi device location — provided the fix's `HorizontalAccuracy` is preserved
  and surfaced on the chart as a horizontal accuracy ring so the user can judge
  its reliability at a glance.

## 5. Built-in Sources & Shared NMEA Hub

### `EncDotNet.S100.Nmea` Extensions

- **New sentence decoders:** Extend `NmeaDecoder` and `NmeaMessages` with
  typed records for `GGA` (fix position, quality, satellites, HDOP, altitude),
  `GLL` (geographic position and validity), `GST` (pseudorange / lat-lon error
  standard deviations for horizontal accuracy), `ROT` (rate of turn °/min),
  `GSA` (DOP and active fix mode), and `ZDA` (UTC date/time), alongside the
  existing `RMC`, `VTG`, `HDT`, and `HDG` decoders.
- **`NmeaLineHub`:** Reference-counted fan-out keyed by a normalized endpoint
  spec (transport, host/port or device path, baud/framing parameters). When the
  user configures the same NMEA 0183 endpoint in AIS, Position, and Weather
  inputs, each domain keeps its own independent UI row, enable toggle, and
  status, while `NmeaLineHub` maintains a single underlying `INmeaConnectionSource`
  (critical for exclusive serial ports and single-client TCP multiplexers) and
  disposes it once the last subscriber detaches.
- **Serial line-source extensibility:** Keep the `INmeaLineSource` /
  `INmeaConnectionSource` seam open for serial port transports so USB/RS-422
  GPS receivers share the exact same hub and decoder pipeline as UDP/TCP and
  replay files.

### `NmeaPositionSource`

Consumes lines from `INmeaLineSource` / `NmeaLineHub` and coalesces multi-sentence
epochs (`RMC`, `GGA`, `GLL`, `VTG`, `HDT`, `HDG`, `GST`, `ROT`, `GSA`, `ZDA`)
into complete `PositionFix` emissions and standalone `HeadingReading` events:

- Each auxiliary field (HDOP, altitude, accuracy from `GST`, true heading from
  `HDT`/`HDG`, rate of turn from `ROT`, speed/course from `VTG`) carries a
  per-field TTL so a slower-cadence sentence enriches fixes without lingering
  indefinitely after that talker drops out.
- Magnetic variation from `RMC` or `HDG` converts magnetic heading to true
  heading when no `HDT` sentence is present.
- Talkers that only emit heading sentences (`HDT`, `HDG`, `ROT`) publish
  `HeadingReading` updates without requiring a position sentence, enabling
  heading supplementation in `AggregatedPositionProvider`.

### `GpsdPositionSource`

Cross-platform built-in TCP JSON client speaking the `gpsd` `?WATCH` protocol
(default port `2947`):

- Parses `TPV` reports into `PositionFix` (coordinates, mode/quality mapping,
  `epx`/`epy` horizontal accuracy, track/COG, speed/SOG, altitude, sensor
  timestamp) and `SKY` reports for `Hdop` and `SatellitesInUse`.
- Handles reconnect backoff and maps `mode <= 1` cleanly to
  `PositionConnectionState.NoFix` / `AcquiringFix`.

### Planned OS Device Location (`DeviceLocationPositionSource`, Slice 5)

In-proc per-OS position source backed by an internal `IPlatformLocationBackend`
abstraction (mirroring `ISecretStore`'s platform-provider pattern):

- **macOS:** CoreLocation (`CLLocationManager`) with the required
  `NSLocationUsageDescription` / `Info.plist` bundle keys and authorization
  mapping to `PositionConnectionState.PermissionDenied`.
- **Windows:** WinRT `Windows.Devices.Geolocation.Geolocator` (or COM
  `ILocation` fallback where needed).
- **Linux:** D-Bus `GeoClue2` desktop portal / agent integration.

Defaults to `PositionStandbyMode.WakeOnFailover` so OS radios are only energized
when actively selected or failed over to, and supports both continuous streaming
and one-shot `GetCurrentPositionAsync` for "My location".

## 6. Out-of-Proc Add-in Contract (`position.provider.v1`)

Out-of-proc position providers reuse the add-in infrastructure introduced in
#1997 without duplicating discovery, trust, supervision, or settings plumbing:

- **Shared host services (`EncDotNet.S100.Addins.Host`):** Reuses `AddinHost`
  (`GetManifest`, `ValidateConfig`, `CheckHealth`, `Shutdown`), `AddinDiscovery`,
  `AddinFingerprint`, `IAddinTrustStore`, `AddinChannelFactory`,
  `AddinOptionSchemaMapper`, and `ISecretStore` (`sc-secret:` references and
  remote secret scoping).
- **Shared process for dual-capability add-ins:** `AddinHostManager` keys
  running child processes by add-in identity so an add-in advertising both
  `ais.provider.v1` and `position.provider.v1` (for example, a Signal K or
  NMEA 2000 gateway add-in) runs once and serves both gRPC capability services
  over the same UDS channel.

### Protocol (`Protos/position/v1/position_provider.proto`)

Lives alongside `ais_provider.proto` in `EncDotNet.S100.Addins.Protocol`
(`package encdotnet.s100.addins.position.v1`,
`csharp_namespace = "EncDotNet.S100.Addins.Protocol.Position.V1"`), defining
service `PositionProvider`:

- **`GetCapabilities(GetPositionCapabilitiesRequest) returns (PositionProviderCapabilities)`:**
  Reports whether the add-in supports continuous streaming, one-shot
  `GetCurrentPosition`, standalone heading/ROT, and accuracy/quality metadata,
  and whether its position is live, simulated or replayed (`source_kind`).
- **`GetCurrentPosition(GetCurrentPositionRequest) returns (PositionFixProto)`:**
  Optional unary RPC for one-shot "My location" lookups (with resolved config
  and requested timeout/accuracy hint).
- **`Stream(stream PositionClientCommand) returns (stream PositionServerMessage)`:**
  Bi-directional subscription stream. The host sends `Subscribe` (with
  host-resolved config) and `Heartbeat`; the add-in streams `PositionFixProto`,
  `HeadingReadingProto`, and `PositionStreamStatusProto`.

### Adapter Library (`EncDotNet.S100.Addins.Position`)

Mirrors `EncDotNet.S100.Addins.Ais`:

- **`GrpcPositionSource`:** Implements `IPositionSource` over a local UDS
  `OutOfProcAddinHost` or remote HTTP/2 TLS `GrpcChannel`, translating proto
  messages into `PositionFix`, `HeadingReading`, and `PositionConnectionStatus`,
  stamping `ReceivedAt` on the host clock, and managing stream reconnects.
- **`PositionEndpointProbe`:** Validates remote gRPC endpoints (`GetManifest` +
  `GetCapabilities`) for the viewer's "Test connection" UI without sending
  saved secrets or local environment variables.

## 7. Viewer Integration, UX & Slices

### Architecture & Coordination

- **`OwnShipPositionCoordinator`:** Single viewer-side coordinator implementing
  `IOwnShipPositionProvider` and switching cleanly between **Simulated**
  (`SteerableOwnShipPositionProvider`), **AIS vessel** (Start from / Shadow),
  and **Position input** (`AggregatedPositionProvider`).
- **Explicit `IsSimulated` status:** `IOwnShipPositionProvider` (and
  `OwnShipPosition` / status metadata) exposes an explicit `IsSimulated` flag
  and live fix state (active provider, `HorizontalAccuracy`, `Quality`,
  stale/no-fix flag), replacing concrete `is SteerableOwnShipPositionProvider`
  type checks across the viewer, traffic alerts, and pick cards.
- **`PositionProviderRegistry` & `PositionInputService`:** Parallel
  `AisProviderRegistry` and `AisInputService`. `PositionInputService` persists
  the ordered list of position inputs (NMEA 0183, `gpsd`, local add-ins, remote
  gRPC endpoints, and later OS Device Location), discovers local
  `position.provider.v1` add-ins at startup, hot-applies edits/reordering to
  `AggregatedPositionProvider` without tearing down unaffected inputs, and
  stops child processes on shutdown.

### Own Ship UX & Map Portrayal

- **Own ship panel live mode:** Enables the **Position input** segment reserved
  in `own-ship-ux.md` P4 once at least one position input is configured. In
  live mode the helm controls, map hull/vector drag, and keyboard steering are
  locked (matching Shadow/Track lock semantics), while displaying the active
  provider name, fix quality, accuracy, satellites/HDOP, and fix age. Switching
  back to **Simulated** seeds the steerable helm at the last known live
  position, course, and speed (held/STOP) so the user can seamlessly continue
  planning or testing from where the ship actually is.
- **Status bar tags:** Extends the compact own-ship status cell (`SIM` / `TRK` /
  `AIS`) with live tags: **`GPS`** (healthy live fix), **`NO FIX`** (connected
  or acquiring without a valid fix), and **`STALE`** (frozen at last known fix
  past the staleness threshold). Tooltip shows the active input name, fix
  quality, horizontal accuracy, and age.
- **Horizontal accuracy ring & stale portrayal:** `OwnShipSource` /
  `OwnShipRenderer` draws a translucent horizontal accuracy ring around the
  own-ship symbol whenever `HorizontalAccuracy` is present and spans a visible
  screen radius (making coarse `Network`/Wi-Fi fixes unmistakable), and applies
  distinct stale/no-fix styling when frozen on fix loss.
- **One-shot "My location":** Exposed in Own ship panel (`Move to ▾ › My
  location`) and chart navigation actions, querying the highest-priority
  capable enabled input via `GetCurrentPositionAsync` to centre the map or
  place a simulated own ship without switching to continuous live mode.
- **MCP & CLI / env-var support:**
  - `get_own_ship` returns live source metadata: `isSimulated`, active provider
    id/name, connection state, `isStale`, `quality`, `horizontalAccuracyMetres`,
    `satellitesInUse`, `hdop`, and sensor/received timestamps.
  - CLI flags and environment variables allow headless/automated startup with a
    configured NMEA 0183 or `gpsd` position input (paralleling existing
    `--own-ship-pos` and AIS flags).

### Implementation Slices

| Slice | Issue | Scope |
|---|---|---|
| Slice 1 | #2062 | Core library (`EncDotNet.S100.DynamicSources.Position`), `AggregatedPositionProvider` (priority, hybrid standby, host-clock staleness, hysteresis, cooldown, heading supplement, freeze on fix loss), and `EncDotNet.S100.Nmea` decoders (`GGA`, `GLL`, `GST`, `ROT`, `GSA`, `ZDA`) + `NmeaLineHub`. |
| Slice 2 | #2063 | Built-in `NmeaPositionSource` (epoch coalescing with per-field TTLs) and `GpsdPositionSource` (TCP JSON `TPV`/`SKY`). |
| Slice 3 | #2064 | Out-of-proc gRPC protocol (`Protos/position/v1/position_provider.proto`), `EncDotNet.S100.Addins.Position` (`GrpcPositionSource`, `PositionEndpointProbe`), and dual-capability shared process support in `AddinHostManager`. |
| Slice 4 | #2065 | Viewer integration: `OwnShipPositionCoordinator`, explicit `IsSimulated`, `PositionProviderRegistry`, `PositionInputService`, Own ship panel live mode & settings UI, status bar (`GPS`/`NO FIX`/`STALE`), accuracy ring & stale portrayal, one-shot "My location", MCP `get_own_ship`, CLI/env-var support. |
| Slice 5 | #2066 | In-proc OS Device Location (`DeviceLocationPositionSource` + `IPlatformLocationBackend` for macOS CoreLocation/`Info.plist`, Windows `Geolocator`/`ILocation`, Linux `GeoClue2`). |

### Settled Design Decisions

- **Separate `PositionFix.Timestamp` and `ReceivedAt`:** Staleness and failover
  always use host `ReceivedAt` via `TimeProvider`, keeping NMEA replay logs and
  drifted GNSS clocks working reliably.
- **Hybrid standby (`HotStandby` vs `WakeOnFailover`):** Passive network/bus
  streams stay hot for instant failover and heading supplementation; process-
  and radio-heavy sources wake only on failover and observe a release cooldown
  after failback.
- **No silent dead reckoning on fix loss:** Total fix loss freezes own ship at
  the last known fix with explicit `STALE` / `NO FIX` status rather than
  extrapolating silently.
- **Allow coarse fallback with accuracy ring:** Lower-priority coarse sources
  (such as OS `Network`/Wi-Fi location) are allowed to serve as fallbacks when
  enabled, paired with a chart horizontal accuracy ring so uncertainty is
  visible.
- **Shared `NmeaLineHub`, independent UI inputs:** AIS, Position, and Weather
  keep separate user-facing inputs while reference-counting shared NMEA
  connections and exclusive serial ports under the hood.
- **Shared add-in host & dual-capability processes:** `position.provider.v1`
  reuses `AddinHost`, trust, discovery, secret scoping, and `AddinHostManager`
  process sharing with `ais.provider.v1`.
- **In-proc OS Device Location:** OS location APIs ship in-proc behind
  `IPlatformLocationBackend` (mirroring `ISecretStore`) rather than as an
  out-of-proc add-in so OS permission prompts and bundle entitlements work
  natively.
- **Explicit `IsSimulated` over concrete type checks:** All viewer/traffic/MCP
  consumers inspect `IsSimulated` on the own-ship contract instead of testing
  for `SteerableOwnShipPositionProvider`.
- **Smooth return to Simulated:** Leaving live Position input seeds the
  steerable helm at the last known position, course, and speed (held), keeping
  the chart state continuous.
